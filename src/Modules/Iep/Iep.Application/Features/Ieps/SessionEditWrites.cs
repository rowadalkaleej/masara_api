using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Events;
using BuildingBlocks.Outbox;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>A session that the caller may change, in a status in which it changes.</summary>
/// <param name="Session">With its results and answers.</param>
/// <param name="On">Its service and its IEP, with the objectives. Only to read.</param>
/// <param name="IsRecordChanged">What the caller sent is another record than there was.</param>
internal sealed record SessionToChange(Session Session, ServiceOnIep On, StudentIepRights Rights, bool IsRecordChanged = false)
{
    /// <summary>It was left open too long when it was read.</summary>
    public bool WasLeftOpenTooLong { get; init; }

    /// <summary>The objectives that had a result in it when it was read.</summary>
    public IReadOnlyList<Guid> HadResultsOf { get; init; } = [];
}

/// <summary>The way of every change of one session: who may do it and in which status, and its line in the history of the IEP. It is no edit of the IEP:
/// it neither moves its version nor tells the care team.</summary>
internal sealed class SessionEditWrites(
    IepDbContext db, IepAccess access, IepReads ieps, SessionRecordReads records, FollowUpCheckReads followUps, ProgressWrites progress,
    ReviewFlagWrites flags, SessionGroupWrites groups, OpenSessionWrites openSessions, SessionFormReads forms, SessionFileNewsWrites fileNews, ICurrentUser user,
    TimeProvider clock)
{
    public Guid UserId => user.UserId ?? Guid.Empty;

    /// <summary>Goes out with the change that is saved next.</summary>
    public void Tell(IIntegrationEvent message) => db.Outbox().Enqueue(message);

    /// <summary>The session, read after the lock of its student's IEPs, as is what the caller may do.</summary>
    /// <param name="refusal">What a reader is told who may not; null for the refusal of what only a Supervisor does.</param>
    /// <param name="statusRefusal">Why it does not allow this in the status it has; null when it does.</param>
    /// <param name="alsoEnded">An IEP that ended allows it too.</param>
    private async Task<Result<SessionToChange>> FindAsync(
        Guid sessionId, uint? expectedVersion, Func<StudentIepRights, Session, bool> may, Error? refusal, Func<Session, Error?> statusRefusal,
        bool alsoEnded, CancellationToken ct)
    {
        StudentIepRights rights = await access.LockIepAsync(await records.IepOfAsync(sessionId, ct), ct);

        // A lower total can have removed it while this waited for the lock.
        if (rights.Right == IepRight.None
            || await db.Sessions.Include(s => s.Results).Include(s => s.Answers).AsSplitQuery().SingleOrDefaultAsync(s => s.Id == sessionId, ct)
                is not { } session)
        {
            return IepErrors.SessionNotFound;
        }

        if (IepAccess.RefusalOf(rights, may(rights, session), refusal) is { } refused)
        {
            return refused;
        }

        // Before anything goes by it, so that no step takes a Room of another branch along.
        await openSessions.LeaveRoomElsewhereAsync(session, rights.Student!.BranchId, ct);
        ServiceOnIep on = await records.ServiceOfAsync(session, ct);
        return !alsoEnded && on.Iep.Status != IepStatus.Active ? on.Iep.IsOpen ? IepErrors.SessionsOnActiveOnly : IepErrors.IepNotOpen
            : statusRefusal(session) is { } notNow ? notNow
            : expectedVersion is { } expected && expected != session.Version ? ConcurrencyErrors.Conflict
            : new SessionToChange(session, on, rights)
            {
                WasLeftOpenTooLong = session.IsLeftOpenTooLong(clock.GetUtcNow()), HadResultsOf = [.. session.Results.Select(r => r.ObjectiveId)],
            };
    }

    /// <summary>The same for who may record it.</summary>
    public Task<Result<SessionToChange>> FindToRecordAsync(
        Guid sessionId, uint? expectedVersion, Func<Session, Error?> statusRefusal, CancellationToken ct) =>
        FindAsync(sessionId, expectedVersion, (r, s) => r.MayRecord(s), IepErrors.SessionNotYours, statusRefusal, alsoEnded: false, ct);

    /// <summary>The same for who may change the IEP.</summary>
    /// <param name="alsoEnded">An IEP that ended allows it too.</param>
    public Task<Result<SessionToChange>> FindToChangeAsync(
        Guid sessionId, uint? expectedVersion, Func<Session, Error?> statusRefusal, bool alsoEnded, CancellationToken ct) =>
        FindAsync(sessionId, expectedVersion, (r, _) => r.Right == IepRight.Change, null, statusRefusal, alsoEnded, ct);

    /// <summary>The same, with the record that the caller sent. It saves nothing, so a refusal here or later leaves everything as it was.</summary>
    public async Task<Result<SessionToChange>> FindWithRecordAsync(ISessionRecordCommand command, Func<Session, Error?> statusRefusal, CancellationToken ct)
    {
        Result<SessionToChange> found = await FindToRecordAsync(command.SessionId, command.ExpectedVersion, statusRefusal, ct);
        if (found.IsFailure)
        {
            return found;
        }

        Result<RecordEdit> edit = await ReadAsync(found.Value!, command.Record!, ct);
        return edit.IsFailure ? edit.Error : found.Value! with { IsRecordChanged = found.Value!.Session.Take(edit.Value!) };
    }

    /// <summary>What the caller makes of the record, or why it is refused. The session stays as it is.</summary>
    public async Task<Result<RecordEdit>> ReadAsync(SessionToChange found, SessionRecordValues record, CancellationToken ct)
    {
        List<ResultEdit> results = [];
        foreach (SessionResultValues values in record.Results!)
        {
            if (found.On.Iep.Objectives.SingleOrDefault(o => o.Id == values.ObjectiveId) is not { } objective)
            {
                return IepErrors.ObjectiveNotFound;
            }

            // A page sends back what it shows, also what the caller does not record. That changes nothing. An objective that was left out stays as it is,
            // whoever may record it: who is responsible can have changed since the page was opened, which does not move the version of the session.
            ResultValue value = SessionRecordReads.ValueOf(values);
            if (value != found.Session.ValueOf(objective.Id))
            {
                results.Add(ResultEdit.Of(found.Session, objective, value));
            }
        }

        Result<IReadOnlyList<AnswerEdit>> answers = await ReadAnswersAsync(found, record.Answers ?? [], ct);
        if (answers.IsFailure)
        {
            return answers.Error;
        }

        RecordEdit edit = new(
            new SessionDetails(record.HeldDate, record.ActualMinutes, Written.OrNull(record.SessionNote), Written.OrNull(record.InternalNote)), results,
            answers.Value!);
        return await RefusalOfAsync(found, edit, ct) is { } refusal ? refusal : edit;
    }

    /// <summary>The answers that differ from those of the session. As with a result, one that was left out stays.</summary>
    private async Task<Result<IReadOnlyList<AnswerEdit>>> ReadAnswersAsync(
        SessionToChange found, IReadOnlyList<SessionAnswerValues> sent, CancellationToken ct)
    {
        (Guid Id, string? Text)[] changed =
        [
            .. sent.Select(v => (Id: v.QuestionId!.Value, Text: Written.OrNull(v.Answer))).Where(v => v.Text != found.Session.AnswerTo(v.Id)?.Text),
        ];
        if (changed.Length == 0)
        {
            return Result.Success<IReadOnlyList<AnswerEdit>>([]);
        }

        if (found.Session.Status == SessionStatus.Complete)
        {
            return IepErrors.SessionAnswersFixed;
        }

        IReadOnlyList<AskedQuestion> asked = (await forms.OfAsync(found.Session, found.On.Iep.Id, ct)).Form.Questions;
        DateTimeOffset now = clock.GetUtcNow();
        AnswerEdit[] edits = [.. changed.Join(asked, c => c.Id, q => q.Id, (c, q) => new AnswerEdit(q, c.Text, now))];
        return edits.Length < changed.Length ? IepErrors.SessionQuestionNotFound : Result.Success<IReadOnlyList<AnswerEdit>>(edits);
    }

    /// <summary>Why the session does not take this from the caller; null when it does.</summary>
    public async Task<Error?> RefusalOfAsync(SessionToChange found, RecordEdit edit, CancellationToken ct)
    {
        DateOnly start = found.On.Iep.StartDate!.Value;
        ChecksOnRecord checks = await followUps.OfAsync(found.On.Iep.Id, found.Rights.Student!, ct);
        return edit.Details.HeldDate < start ? IepErrors.SessionHeldBeforeStart(start)
            : edit.Details.HeldDate > checks.Today ? IepErrors.SessionHeldInFuture
            : edit.Results.Select(r => RefusalOf(found, r, checks, edit.Details.HeldDate)).FirstOrDefault(r => r is not null) ?? RefusalOfCheck(found, edit);
    }

    /// <summary>The caller is the one who recorded last. The session gets another version by it, also when only a result changed.</summary>
    /// <returns>Whether it was somebody else before.</returns>
    public bool SetRecorder(Session session) => SetRecorder(session, UserId);

    /// <param name="by">Whose values it has.</param>
    public bool SetRecorder(Session session, Guid by)
    {
        bool isAnother = session.SetRecorder(by);
        Touch(session);
        return isAnother;
    }

    /// <summary>The session gets another version, also when nothing in its own row changed.</summary>
    public void Touch(Session session) => db.Entry(session).Property(s => s.RecordedBy).IsModified = true;

    /// <summary>Saves the record together with the step that ends the recording, or does neither. The line in the history names who took the step, so there is
    /// no other one for what they recorded with it.</summary>
    /// <param name="mayMiss">The step is taken while something is missing, too.</param>
    /// <param name="step">Takes what the session forms ask, who does it and when.</param>
    public async Task<Result<IepSessionRecord>> FinishAsync(
        ISessionRecordCommand command, Func<Session, Error?> statusRefusal, bool mayMiss, IepHistoryKind kind,
        Action<Session, AskedOfSession, Guid, DateTimeOffset> step, CancellationToken ct)
    {
        Result<SessionToChange> found = await FindWithRecordAsync(command, statusRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Session session = found.Value!.Session;
        AskedOfSession form = (await forms.OfAsync(session, found.Value.On.Iep.Id, ct)).Form;
        if (!mayMiss && session.MissingWith(form) is { Count: > 0 } missing)
        {
            return IepErrors.SessionMissing(missing, form);
        }

        if (found.Value.IsRecordChanged)
        {
            SetRecorder(session);
        }

        SessionStatus before = session.Status;
        step(session, form, UserId, clock.GetUtcNow());
        await LogStatusAsync(found.Value, kind, before, ct);
        if (session.Status != SessionStatus.Complete)
        {
            return await SaveAsync(found.Value, ct);
        }

        // From now on the guardians can read it, with the files that were shown to them before.
        await fileNews.OfSessionAsync(session, found.Value.On.Iep, UserId, ct);
        return await SaveCompleteAsync(found.Value, ct);
    }

    /// <summary>A line of the history about one of its values.</summary>
    public Task LogAsync(SessionToChange found, IepHistoryKind kind, string field, IepValue? before, IepValue? after, CancellationToken ct) =>
        LogAsync(found, kind, [new IepChange(field, before, after)], ct);

    /// <summary>A line about its substitute, after the change.</summary>
    /// <param name="before">Null for nobody.</param>
    public async Task LogSubstituteAsync(SessionToChange found, Guid? before, CancellationToken ct)
    {
        Guid? now = found.Session.SubstituteId;
        IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync(new[] { before, now }.OfType<Guid>(), ct);
        await LogAsync(found, IepHistoryKind.SubstituteChanged, "substitute", NameOf(before), NameOf(now), ct);

        IepValue? NameOf(Guid? id) => id is { } known ? names[known] : null;
    }

    /// <summary>A line about its status.</summary>
    /// <param name="before">The status that it had.</param>
    /// <param name="also">What else the line says.</param>
    public Task LogStatusAsync(
        SessionToChange found, IepHistoryKind kind, SessionStatus before, CancellationToken ct, params IReadOnlyList<IepChange> also) =>
        LogAsync(found, kind, [new IepChange("status", IepValue.Of(before.ToString()), IepValue.Of(found.Session.Status.ToString())), .. also], ct);

    /// <summary>A line that says nothing but which session it is about.</summary>
    public async Task LogNameAsync(SessionToChange found, IepHistoryKind kind, CancellationToken ct) =>
        Log(found, kind, [new IepChange("session", null, await NameAsync(found, ct))]);

    /// <summary>Saves it, and answers with it as the caller sees it from now on. One that is signed was held, also while something is missing: the days without a
    /// session go by it, and nothing else does.</summary>
    public async Task<IepSessionRecord> SaveAsync(SessionToChange found, CancellationToken ct)
    {
        TellClosed(found);
        await FollowGroupAsync(found, ct);
        await db.SaveChangesAsync(ct);
        if (found.Session.Status == SessionStatus.Incomplete)
        {
            await flags.FollowAllAsync(found.On.Iep, ct);
            await db.SaveChangesAsync(ct);
        }

        return await records.ItemAsync(found.Session, found.On, found.Rights, ct);
    }

    /// <summary>The same for one that is Complete now, or that is and says something else: its objectives follow it, also one whose result was
    /// cleared. First it is saved, because their progress is worked out from what is stored.</summary>
    public async Task<IepSessionRecord> SaveCompleteAsync(SessionToChange found, CancellationToken ct)
    {
        TellClosed(found);
        await FollowGroupAsync(found, ct);
        await db.SaveChangesAsync(ct);
        await progress.FollowProgressAsync(found.On.Iep, [.. found.HadResultsOf.Union(found.Session.Results.Select(r => r.ObjectiveId))], UserId, ct);
        await db.SaveChangesAsync(ct);

        // The board says where each objective stands by now.
        return await records.ItemAsync(found.Session, await records.ServiceOfAsync(found.Session, ct), found.Rights, ct);
    }

    private async Task FollowGroupAsync(SessionToChange found, CancellationToken ct)
    {
        if (db.Entry(found.Session).Property(s => s.HeldDate).IsModified)
        {
            // Held on the day of a group that it left, or not on that after all.
            await groups.FollowHeldAsync(found.Session, ct);
        }

        Guid branchId = found.Rights.Student!.BranchId;
        await groups.LeaveOthersElsewhereAsync(found.Session, branchId, ct);
        await groups.FollowAsync(branchId, ct);
    }

    /// <summary>However it was closed, nobody has to do it any more.</summary>
    private void TellClosed(SessionToChange found)
    {
        if (found.WasLeftOpenTooLong && found.Session.RunningSince is null)
        {
            Tell(new LeftOpenSessionClosed(Guid.CreateVersion7(), clock.GetUtcNow(), found.On.Iep.Id, found.On.Iep.StudentId, found.Session.Id));
        }
    }

    /// <summary>A result can be cleared whatever the held date is.</summary>
    private static Error? RefusalOf(SessionToChange found, ResultEdit edit, ChecksOnRecord checks, DateOnly? heldDate) =>
        found.Rights.RefusalOfResult(
            found.Session, edit.Objective, edit.CheckOfMastery, checks, edit.Value == ResultValue.Blank ? null : heldDate) is { } refusal
            ? IepErrors.ResultRefused(refusal, edit.Objective.Id)
            : edit.Value == ResultValue.Blank ? null : edit.Value.RefusalFor(edit.Objective);

    /// <summary>A follow-up check that the session has does not go to a day before its own. <see cref="StudentIepRights.RefusalOfResult"/> does not say so: it is asked
    /// only of the results that are changed, and here the held date is. It is also about a check that the caller does not record.</summary>
    private static Error? RefusalOfCheck(SessionToChange found, RecordEdit edit) => found.On.Iep.Objectives.FirstOrDefault(o =>
        edit.Details.HeldDate < o.CheckOn && o.IsCheckedBy(found.Session.ResultOf(o.Id))
            && !edit.Results.Any(r => r.Objective.Id == o.Id && r.Value == ResultValue.Blank)) is { } objective
        ? IepErrors.ResultRefused(ResultRefusal.BeforeCheck, objective.Id) : null;

    /// <summary>A line about several of its values.</summary>
    public Task LogAsync(SessionToChange found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, CancellationToken ct) =>
        LogAsync(found, kind, changes, null, ct);

    /// <summary>A line that tells something of what is in the session. Of a Draft it is only for who reads that, until it is signed.</summary>
    public Task LogOfContentAsync(SessionToChange found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, CancellationToken ct) =>
        LogAsync(found, kind, changes, found.Session.Status == SessionStatus.Draft ? found.Session.Id : null, ct);

    private async Task LogAsync(
        SessionToChange found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, Guid? draftSessionId, CancellationToken ct)
    {
        IepValue of = await NameAsync(found, ct);
        Log(found, kind, [.. changes.Select(c => c with { Of = of })], draftSessionId);
    }

    private async Task<IepValue> NameAsync(SessionToChange found, CancellationToken ct) =>
        found.Session.Named(found.On.Service, await ieps.NameAsync(found.On.Service.ProviderId, ct));

    private void Log(SessionToChange found, IepHistoryKind kind, IReadOnlyList<IepChange> changes, Guid? draftSessionId = null) =>
        db.History.Add(IepHistoryEntry.Of(found.On.Iep.Id, kind, changes, UserId, clock.GetUtcNow(), draftSessionId));
}
