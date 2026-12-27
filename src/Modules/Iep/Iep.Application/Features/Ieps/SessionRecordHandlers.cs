using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Catalog.Contracts;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>One session with its record, as the API shows it.</summary>
internal sealed class SessionRecordReads(IepDbContext db, IepReads ieps, SessionReads sessions)
{
    /// <summary>The empty id when there is no such session.</summary>
    public Task<Guid> IepOfAsync(Guid sessionId, CancellationToken ct) =>
        db.Sessions.Where(s => s.Id == sessionId).Join(db.SessionServices, s => s.SessionServiceId, v => v.Id, (s, v) => v.IepId).SingleOrDefaultAsync(ct);

    /// <summary>Its service and its IEP with the objectives, to read.</summary>
    public async Task<ServiceOnIep> ServiceOfAsync(Session session, CancellationToken ct)
    {
        SessionService service = await db.SessionServices.AsNoTracking().SingleAsync(s => s.Id == session.SessionServiceId, ct);
        return new ServiceOnIep(service, await db.Ieps.AsNoTracking().Include(i => i.Objectives).SingleAsync(i => i.Id == service.IepId, ct));
    }

    /// <param name="session">With its results.</param>
    /// <param name="on">With the objectives.</param>
    /// <param name="rights">The caller's.</param>
    public async Task<IepSessionRecord> ItemAsync(Session session, ServiceOnIep on, StudentIepRights rights, CancellationToken ct)
    {
        IepSession item = (await sessions.ItemsAsync([session], new Dictionary<Guid, ServiceOnIep> { [on.Service.Id] = on }, rights.MayRecord, ct))[0];
        IndividualPlan iep = on.Iep;
        bool isHidden = SessionReads.IsHidden(session, rights.MayRecord(session));
        IepObjective[] onBoard = isHidden ? [] :
        [
            .. IepReads.InOrder(iep.Objectives.Where(o => session.ResultOf(o.Id) is not null
                || (item.CanStart || item.CanRecord) && !o.IsPending && rights.RefusalOfResult(o) is not ResultRefusal.NotYours)),
        ];
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(
            onBoard.Select(o => o.ResponsibleId).Append(session.RecordedBy).Append(session.SignedBy).Append(session.CompletedBy).OfType<Guid>(), ct);
        return new IepSessionRecord(
            item.Id, IepReads.StudentOf(rights.Student!), new IepOfSession(iep.Id, iep.Status.ToString(), iep.StartDate, iep.EndDate), item.SessionServiceId,
            item.Service, item.Number, item.Total, item.Provider, item.Minutes, item.PlannedDate, item.HeldDate, item.Status, item.Priority, item.IsMine,
            isHidden,
            isHidden ? null : session.RunningSince,
            isHidden ? null : session.ActualMinutes,
            isHidden ? null : session.SessionNote,
            isHidden ? null : session.InternalNote,
            isHidden ? null : PersonOf(session.RecordedBy),
            PersonOf(session.SignedBy), session.SignedAt, PersonOf(session.CompletedBy), session.CompletedAt,
            isHidden || session.RecordedBy is null ? null : MissingOf(session),
            [.. onBoard.Select(o => ObjectiveOf(o, session.ResultOf(o.Id), rights.RefusalOfResult(o), item.CanRecord, PersonOf(o.ResponsibleId)))],
            item.CanStart,
            CanUndoStart: item.CanRecord && session.UndoStartRefusal is null,
            item.CanRecord,
            CanSign: item.CanRecord && session.SignRefusal is null,
            CanComplete: item.CanRecord && session.CompleteRefusal is null,
            item.Version);

        IepPerson? PersonOf(Guid? id) => id is { } known ? people[known] : null;
    }

    public static IReadOnlyList<string> MissingOf(Session session) => [.. session.Missing.Select(m => m.ToString())];

    public static ResultValue ValueOf(SessionResultValues v) =>
        new(v.Score, v.Quantity, v.Correct, v.Attempts, v.HelpGiven is { } help ? Enum.Parse<HelpGiven>(help) : null, Written.OrNull(v.Note));

    private static IepSessionObjective ObjectiveOf(IepObjective o, SessionResult? result, ResultRefusal? refusal, bool canRecord, IepPerson? responsible) => new(
        o.Id, new IepText(o.PerformanceAr, o.PerformanceEn), new IepText(o.ConditionAr, o.ConditionEn), new IepText(o.CriterionAr, o.CriterionEn),
        o.MeasurementType.ToString(), o.UnitAr is null && o.UnitEn is null ? null : new IepText(o.UnitAr, o.UnitEn), o.Target, o.Direction, o.Trials,
        o.Status.ToString(), responsible,
        result is { } r ? new IepSessionResult(r.Score, r.Quantity, r.Correct, r.Attempts, r.Percentage, r.HelpGiven?.ToString(), r.Note) : null,
        canRecord && refusal is null, refusal?.ToString());
}

internal sealed class GetSessionHandler(IepDbContext db, IepAccess access, SessionRecordReads records) : IQueryHandler<GetSessionQuery, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(GetSessionQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(await records.IepOfAsync(query.SessionId, ct), ct);
        if (rights.Right == IepRight.None
            || await db.Sessions.AsNoTracking().Include(s => s.Results).SingleOrDefaultAsync(s => s.Id == query.SessionId, ct) is not { } session)
        {
            return IepErrors.SessionNotFound;
        }

        return await records.ItemAsync(session, await records.ServiceOfAsync(session, ct), rights, ct);
    }
}

// ---- the start

internal sealed class StartSessionHandler(SessionEditWrites edits, BranchDateReads dates, TimeProvider clock)
    : ICommandHandler<StartSessionCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(StartSessionCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, command.ExpectedVersion, s => s.StartRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        found.Value!.Session.Start(await dates.TodayAsync(found.Value.Rights.Student!, ct), edits.UserId, clock.GetUtcNow());
        await edits.LogStatusAsync(found.Value, IepHistoryKind.SessionStarted, SessionStatus.Planned, ct);
        return await edits.SaveAsync(found.Value, ct);
    }
}

/// <summary>It does not bring the service to its total, which can be lower by now: the next edit of the service does.</summary>
internal sealed class UndoSessionStartHandler(SessionEditWrites edits, BranchDateReads dates) : ICommandHandler<UndoSessionStartCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(UndoSessionStartCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, command.ExpectedVersion, s => s.UndoStartRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        found.Value!.Session.UndoStart(found.Value.On.Service, await dates.TodayAsync(found.Value.Rights.Student!, ct));
        await edits.LogStatusAsync(found.Value, IepHistoryKind.SessionStartUndone, SessionStatus.Draft, ct);
        return await edits.SaveAsync(found.Value, ct);
    }
}

// ---- the record

internal abstract class SessionRecordValidator<T> : AbstractValidator<T>
    where T : ISessionRecordCommand
{
    protected SessionRecordValidator()
    {
        RuleFor(c => c.Record).NotNull();
        RuleFor(c => c.Record!).SetValidator(new SessionRecordValuesValidator()).When(c => c.Record is not null);
    }
}

/// <summary>Not inside the generic class above: every validator of the assembly is registered, and one in there would be an open generic.</summary>
internal sealed class SessionRecordValuesValidator : AbstractValidator<SessionRecordValues>
{
    public SessionRecordValuesValidator()
    {
        RuleFor(r => r.ActualMinutes).InclusiveBetween(1, Session.MaxActualMinutes);
        RuleFor(r => r.SessionNote).MaximumLength(Written.NoteMaxLength);
        RuleFor(r => r.InternalNote).MaximumLength(Written.NoteMaxLength);

        // Left out by mistake they would all be cleared.
        RuleFor(r => r.Results).NotNull();
        RuleFor(r => r.Results).Must(r => r is null || r.All(v => v is not null) && r.DistinctBy(v => v.ObjectiveId).Count() == r.Count)
            .WithErrorCode(ValidationErrorCodes.Invalid);
        RuleForEach(r => r.Results).SetValidator(new SessionResultValuesValidator());
    }
}

/// <summary>Which of the three shapes it needs is up to the objective.</summary>
internal sealed class SessionResultValuesValidator : AbstractValidator<SessionResultValues>
{
    public SessionResultValuesValidator()
    {
        RuleFor(v => v.ObjectiveId).NotNull();
        RuleFor(v => v.Score).InclusiveBetween(CatalogDefinitions.LowestRating, CatalogDefinitions.HighestRating);
        RuleFor(v => v.Quantity).InclusiveBetween(0, IepObjective.MaxQuantity);
        RuleFor(v => v.Attempts).GreaterThanOrEqualTo(1);
        RuleFor(v => v.Correct).GreaterThanOrEqualTo(0);
        RuleFor(v => v.Correct).Must((v, correct) => !(correct > v.Attempts)).WithErrorCode(ValidationErrorCodes.Range);
        RuleFor(v => v.HelpGiven).Must(h => h is null || Enum.GetNames<HelpGiven>().Contains(h)).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleFor(v => v.Note).MaximumLength(Written.NoteMaxLength);
    }
}

internal sealed class RecordSessionValidator : SessionRecordValidator<RecordSessionCommand>;

internal sealed class RecordSessionHandler(SessionEditWrites edits) : ICommandHandler<RecordSessionCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(RecordSessionCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindWithRecordAsync(command, s => s.RecordRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        bool hasStopped = !command.KeepRunning && found.Value!.Session.StopRunning();
        if ((found.Value!.IsRecordChanged || hasStopped) && edits.GoOn(found.Value.Session))
        {
            await edits.LogNameAsync(found.Value, IepHistoryKind.SessionRecorded, ct);
        }

        return await edits.SaveAsync(found.Value, ct);
    }
}

// ---- the signature. Its line in the history names who signed or completed, so there is no other line for what they recorded with it.

internal sealed class SignSessionValidator : SessionRecordValidator<SignSessionCommand>;

internal sealed class SignSessionHandler(SessionEditWrites edits, TimeProvider clock) : ICommandHandler<SignSessionCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(SignSessionCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindWithRecordAsync(command, s => s.SignRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Session session = found.Value!.Session;
        if (!command.FinishLater && session.Missing is { Count: > 0 } missing)
        {
            return IepErrors.SessionMissing(missing);
        }

        if (found.Value.IsRecordChanged)
        {
            edits.GoOn(session);
        }

        session.Sign(edits.UserId, clock.GetUtcNow());
        await edits.LogStatusAsync(found.Value, IepHistoryKind.SessionSigned, SessionStatus.Draft, ct);
        return await edits.SaveAsync(found.Value, ct);
    }
}

internal sealed class CompleteSessionValidator : SessionRecordValidator<CompleteSessionCommand>;

internal sealed class CompleteSessionHandler(SessionEditWrites edits, TimeProvider clock) : ICommandHandler<CompleteSessionCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(CompleteSessionCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindWithRecordAsync(command, s => s.CompleteRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Session session = found.Value!.Session;
        if (session.Missing is { Count: > 0 } missing)
        {
            return IepErrors.SessionMissing(missing);
        }

        if (found.Value.IsRecordChanged)
        {
            edits.GoOn(session);
        }

        session.Complete(edits.UserId, clock.GetUtcNow());
        await edits.LogStatusAsync(found.Value, IepHistoryKind.SessionCompleted, SessionStatus.Incomplete, ct);
        return await edits.SaveAsync(found.Value, ct);
    }
}
