using BuildingBlocks;
using BuildingBlocks.Concurrency;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>A session that the caller may change, in a status in which it changes.</summary>
/// <param name="Session">With its results.</param>
/// <param name="On">Its service and its IEP, with the objectives. Only to read.</param>
/// <param name="IsRecordChanged">What the caller sent is another record than there was.</param>
internal sealed record SessionToChange(Session Session, ServiceOnIep On, StudentIepRights Rights, bool IsRecordChanged = false);

/// <summary>The way of every change of one session: who may do it and in which status, and its line in the history of the IEP. It is no edit of the IEP:
/// it neither moves its version nor tells anybody.</summary>
internal sealed class SessionEditWrites(
    IepDbContext db, IepAccess access, IepReads ieps, SessionRecordReads records, BranchDateReads dates, ICurrentUser user, TimeProvider clock)
{
    public Guid UserId => user.UserId ?? Guid.Empty;

    /// <summary>The session, read after the lock of its student's IEPs, as is what the caller may do.</summary>
    /// <param name="refusal">What a reader is told who may not; null for the refusal of what only a Supervisor does.</param>
    /// <param name="statusRefusal">Why it does not allow this in the status it has; null when it does.</param>
    public async Task<Result<SessionToChange>> FindAsync(
        Guid sessionId, uint? expectedVersion, Func<StudentIepRights, Session, bool> may, Error? refusal, Func<Session, Error?> statusRefusal,
        CancellationToken ct)
    {
        StudentIepRights rights = await access.LockIepAsync(await records.IepOfAsync(sessionId, ct), ct);

        // A lower total can have removed it while this waited for the lock.
        if (rights.Right == IepRight.None || await db.Sessions.Include(s => s.Results).SingleOrDefaultAsync(s => s.Id == sessionId, ct) is not { } session)
        {
            return IepErrors.SessionNotFound;
        }

        if (IepAccess.RefusalOf(rights, may(rights, session), refusal) is { } refused)
        {
            return refused;
        }

        ServiceOnIep on = await records.ServiceOfAsync(session, ct);
        return on.Iep.Status != IepStatus.Active ? on.Iep.IsOpen ? IepErrors.SessionsOnActiveOnly : IepErrors.IepNotOpen
            : statusRefusal(session) is { } notNow ? notNow
            : expectedVersion is { } expected && expected != session.Version ? ConcurrencyErrors.Conflict
            : new SessionToChange(session, on, rights);
    }

    /// <summary>The same for who may record it.</summary>
    public Task<Result<SessionToChange>> FindToRecordAsync(
        Guid sessionId, uint? expectedVersion, Func<Session, Error?> statusRefusal, CancellationToken ct) =>
        FindAsync(sessionId, expectedVersion, (r, s) => r.MayRecord(s), IepErrors.SessionNotYours, statusRefusal, ct);

    /// <summary>The same, with the record that the caller sent. It saves nothing, so a refusal here or later leaves everything as it was.</summary>
    public async Task<Result<SessionToChange>> FindWithRecordAsync(ISessionRecordCommand command, Func<Session, Error?> statusRefusal, CancellationToken ct)
    {
        Result<SessionToChange> found = await FindToRecordAsync(command.SessionId, command.ExpectedVersion, statusRefusal, ct);
        if (found.IsFailure)
        {
            return found;
        }

        SessionRecordValues record = command.Record!;
        DateOnly start = found.Value!.On.Iep.StartDate!.Value;
        if (record.HeldDate < start)
        {
            return IepErrors.SessionHeldBeforeStart(start);
        }

        if (record.HeldDate > await dates.TodayAsync(found.Value.Rights.Student!, ct))
        {
            return IepErrors.SessionHeldInFuture;
        }

        Result<bool> results = TakeResults(found.Value, record.Results!);
        if (results.IsFailure)
        {
            return results.Error;
        }

        bool isOther = found.Value.Session.Take(new SessionDetails(
            record.HeldDate, record.ActualMinutes, Written.OrNull(record.SessionNote), Written.OrNull(record.InternalNote)));
        return found.Value with { IsRecordChanged = isOther || results.Value };
    }

    /// <summary>The caller is the one who recorded last. The session gets another version by it, also when only a result changed.</summary>
    /// <returns>Whether it was somebody else before.</returns>
    public bool SetRecorder(Session session)
    {
        bool isAnother = session.SetRecorder(UserId);
        db.Entry(session).Property(s => s.RecordedBy).IsModified = true;
        return isAnother;
    }

    /// <summary>Saves the record together with the step that ends the recording, or does neither. The line in the history names who took the step, so there is
    /// no other one for what they recorded with it.</summary>
    /// <param name="mayMiss">The step is taken while something is missing, too.</param>
    /// <param name="step">Takes who does it and when.</param>
    public async Task<Result<IepSessionRecord>> FinishAsync(
        ISessionRecordCommand command, Func<Session, Error?> statusRefusal, bool mayMiss, IepHistoryKind kind, Action<Session, Guid, DateTimeOffset> step,
        CancellationToken ct)
    {
        Result<SessionToChange> found = await FindWithRecordAsync(command, statusRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Session session = found.Value!.Session;
        if (!mayMiss && session.Missing is { Count: > 0 } missing)
        {
            return IepErrors.SessionMissing(missing);
        }

        if (found.Value.IsRecordChanged)
        {
            SetRecorder(session);
        }

        SessionStatus before = session.Status;
        step(session, UserId, clock.GetUtcNow());
        await LogStatusAsync(found.Value, kind, before, ct);
        return await SaveAsync(found.Value, ct);
    }

    /// <summary>A line of the history about one of its values.</summary>
    public async Task LogAsync(SessionToChange found, IepHistoryKind kind, string field, IepValue? before, IepValue? after, CancellationToken ct) =>
        Log(found, kind, new IepChange(field, before, after, await NameAsync(found, ct)));

    /// <summary>A line about its status.</summary>
    /// <param name="before">The status that it had.</param>
    public Task LogStatusAsync(SessionToChange found, IepHistoryKind kind, SessionStatus before, CancellationToken ct) =>
        LogAsync(found, kind, "status", IepValue.Of(before.ToString()), IepValue.Of(found.Session.Status.ToString()), ct);

    /// <summary>A line that says nothing but which session it is about.</summary>
    public async Task LogNameAsync(SessionToChange found, IepHistoryKind kind, CancellationToken ct) =>
        Log(found, kind, new IepChange("session", null, await NameAsync(found, ct)));

    /// <summary>Saves it, and answers with it as the caller sees it from now on.</summary>
    public async Task<IepSessionRecord> SaveAsync(SessionToChange found, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        return await records.ItemAsync(found.Session, found.On, found.Rights, ct);
    }

    /// <summary>An objective that was left out stays as it is, whoever may record it: who is responsible can have changed since the page was opened, which
    /// does not move the version of the session. Only a blank entry clears a result.</summary>
    /// <returns>Whether something changed.</returns>
    private static Result<bool> TakeResults(SessionToChange found, IReadOnlyList<SessionResultValues> sent)
    {
        (Session session, IReadOnlyList<IepObjective> objectives) = (found.Session, found.On.Iep.Objectives);
        bool isOther = false;
        foreach (SessionResultValues values in sent)
        {
            if (objectives.SingleOrDefault(o => o.Id == values.ObjectiveId) is not { } objective)
            {
                return IepErrors.ObjectiveNotFound;
            }

            // A page sends back what it shows, also what the caller does not record. That changes nothing.
            ResultValue value = SessionRecordReads.ValueOf(values);
            if (value == (session.ResultOf(objective.Id)?.Value ?? ResultValue.Blank))
            {
                continue;
            }

            if (found.Rights.RefusalOfResult(objective) is { } refusal)
            {
                return IepErrors.ResultRefused(refusal, objective.Id);
            }

            if (value == ResultValue.Blank)
            {
                session.Clear(objective.Id);
            }
            else if (value.RefusalFor(objective) is { } unfit)
            {
                return unfit;
            }
            else
            {
                session.Take(objective, value);
            }

            isOther = true;
        }

        return isOther;
    }

    /// <summary>Its service, with who gives that now, and its number.</summary>
    private async Task<IepValue> NameAsync(SessionToChange found, CancellationToken ct)
    {
        IepValue service = found.On.Service.Named(await ieps.NameAsync(found.On.Service.ProviderId, ct));
        return new IepValue(null, $"{service.Ar}, {found.Session.Number}", $"{service.En}, {found.Session.Number}");
    }

    private void Log(SessionToChange found, IepHistoryKind kind, IepChange change) =>
        db.History.Add(IepHistoryEntry.Of(found.On.Iep.Id, kind, [change], UserId, clock.GetUtcNow()));
}
