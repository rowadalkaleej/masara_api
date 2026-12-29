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
internal sealed class SessionRecordReads(
    IepDbContext db, IepReads ieps, SessionReads sessions, FollowUpCheckReads followUps, SessionFileReads files, TimeProvider clock)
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

    /// <param name="session">With its results and answers.</param>
    /// <param name="on">With the objectives.</param>
    /// <param name="rights">The caller's.</param>
    public async Task<IepSessionRecord> ItemAsync(Session session, ServiceOnIep on, StudentIepRights rights, CancellationToken ct)
    {
        IndividualPlan iep = on.Iep;
        IepSession item = (await sessions.ItemsAsync([session], await sessions.ViewsAsync(iep, [on.Service], rights, ct), ct))[0];
        bool isHidden = SessionReads.IsHidden(session, rights);
        bool takesResults = item.CanRecord || item.CanChange || item.CanPropose;
        ChecksOnRecord checks = await followUps.OfAsync(iep.Id, rights.Student!, ct);
        IepObjective[] onBoard = isHidden ? [] :
        [
            .. IepReads.InOrder(iep.Objectives.Where(o => session.ResultOf(o.Id) is not null
                || (item.CanStart || takesResults) && !o.IsPending && RefusalOf(o) is not ResultRefusal.NotYours)),
        ];
        FormAndFiles form = isHidden ? FormAndFiles.Hidden : await files.OfAsync(session, iep, rights, ct);
        bool isActive = iep.Status == IepStatus.Active;
        List<SessionChange> changes = await db.SessionChanges.AsNoTracking().Where(c => c.SessionId == session.Id)
            .OrderByDescending(c => c.MadeAt).ThenByDescending(c => c.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(
            onBoard.Select(o => o.ResponsibleId).Append(session.RecordedBy).Append(session.SignedBy).Append(session.CompletedBy)
                .Concat(changes.SelectMany(c => new[] { c.MadeBy, c.DecidedBy })).OfType<Guid>(), ct);
        return new IepSessionRecord(
            item.Id, IepReads.StudentOf(rights.Student!), new IepOfSession(iep.Id, iep.Status.ToString(), iep.StartDate, iep.EndDate), item.SessionServiceId,
            item.Service, item.Number, item.Total, item.Provider, item.Substitute, item.Minutes, item.PlannedDate, item.HeldDate, item.Status, item.Priority,
            item.NotHeld, item.IsEnteredLate, item.NeedsRecording, item.IsUnfinished, item.HasWaitingChange, item.IsHiddenFromGuardian, item.IsReadByGuardian,
            item.IsMine, isHidden,
            isHidden ? null : session.RunningSince,
            IsLeftOpenTooLong: !isHidden && session.IsLeftOpenTooLong(clock.GetUtcNow()),
            isHidden ? null : session.ActualMinutes,
            isHidden ? null : session.SessionNote,
            isHidden ? null : session.InternalNote,
            isHidden ? null : PersonOf(session.RecordedBy),
            PersonOf(session.SignedBy), session.SignedAt, PersonOf(session.CompletedBy), session.CompletedAt,
            isHidden || session.RecordedBy is null ? null : form.Missing,
            [.. onBoard.Select(o => ObjectiveOf(o, session.ResultOf(o.Id), RefusalOf(o), takesResults, PersonOf(o.ResponsibleId)))],
            [
                .. changes.Select(c => new IepSessionChange(
                    c.Id, c.Status.ToString(), people[c.MadeBy], c.MadeAt, c.Reason, RecordOf(c.ReadBefore(), iep), RecordOf(c.ReadAfter(), iep), PersonOf(c.DecidedBy),
                    c.DecidedAt, c.RejectReason, c.RejectCode?.ToString())),
            ],
            form.Questions, form.RequiredFiles, form.Files, form.Removals,
            AreFilesOfGroup: rights.Right == IepRight.Change && session.WasHeldInGroup,
            CanAddFile: isActive && rights.MayRecord(session) && session.FileRefusal is null,
            CanRequireFile: isActive && rights.Right == IepRight.Change && session.RequireFileRefusal is null,
            item.CanStart,
            item.CanEnterAsHeld,
            CanUndoStart: item.CanRecord && session.UndoStartRefusal is null && form.Files.Count == 0,
            item.CanRecord,
            CanSign: item.CanRecord && session.SignRefusal is null,
            CanComplete: item.CanRecord && session.CompleteRefusal is null,
            item.CanMarkNotHeld, item.CanSetBack, item.CanSetSubstitute, item.CanChange, item.CanPropose, item.CanDecide, item.CanSetGuardianView,
            item.Version);

        ResultRefusal? RefusalOf(IepObjective o) => rights.RefusalOfResult(session, o, session.ResultOf(o.Id)?.CheckOfMastery, checks, session.HeldDate);

        IepPerson? PersonOf(Guid? id) => id is { } known ? people[known] : null;
    }

    /// <summary>One side of a change.</summary>
    /// <param name="iep">With the objectives.</param>
    public static IepKeptRecord RecordOf(KeptRecord record, IndividualPlan iep) => new(
        record.Details.HeldDate, record.Details.ActualMinutes, record.Details.SessionNote, record.Details.InternalNote,
        [
            .. from o in IepReads.InOrder(iep.Objectives)
               join r in record.Results on o.Id equals r.ObjectiveId
               select new IepKeptResult(
                   o.Id, new IepText(o.PerformanceAr, o.PerformanceEn), r.MeasurementType.ToString(), IepReads.TextOf(r.UnitAr, r.UnitEn), ResultOf(r.Value)),
        ]);

    /// <summary>Whether the numbers of a session go by the measure of the objective, so that it has to stay: a result, also in a session that is not signed,
    /// or one in a change that waits.</summary>
    public async Task<bool> IsMeasuredAsync(IepObjective objective, CancellationToken ct) =>
        await db.SessionResults.AnyAsync(r => r.ObjectiveId == objective.Id, ct)
            || (await db.SessionChanges.AsNoTracking().OfIep(db, objective.IepId).Where(c => c.Status == SessionChangeStatus.Waiting).ToListAsync(ct))
                .Exists(c => c.ReadAfter().Results.Any(r => r.ObjectiveId == objective.Id));

    public static ResultValue ValueOf(SessionResultValues v) =>
        new(v.Score, v.Quantity, v.Correct, v.Attempts, v.HelpGiven is { } help ? Enum.Parse<HelpGiven>(help) : null, Written.OrNull(v.Note));

    private static IepSessionObjective ObjectiveOf(IepObjective o, SessionResult? result, ResultRefusal? refusal, bool takesResults, IepPerson? responsible) => new(
        o.Id, new IepText(o.PerformanceAr, o.PerformanceEn), new IepText(o.ConditionAr, o.ConditionEn), new IepText(o.CriterionAr, o.CriterionEn),
        o.MeasurementType.ToString(), IepReads.TextOf(o.UnitAr, o.UnitEn), o.Target, o.Direction, o.Trials, o.Status.ToString(), responsible,
        result is null ? null : ResultOf(result.Value), takesResults && refusal is null, refusal?.ToString(),
        result is null ? o.Status == IepObjectiveStatus.Mastered && refusal is null : result.CheckOfMastery is not null);

    private static IepSessionResult ResultOf(ResultValue v) =>
        new(v.Score, v.Quantity, v.Correct, v.Attempts, v.ToPercentage(), v.Help?.ToString(), v.Note);
}

internal sealed class GetSessionHandler(IepDbContext db, IepAccess access, SessionRecordReads records) : IQueryHandler<GetSessionQuery, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(GetSessionQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(await records.IepOfAsync(query.SessionId, ct), ct);
        if (rights.Right == IepRight.None
            || await db.Sessions.AsNoTracking().Include(s => s.Results).Include(s => s.Answers).AsSplitQuery()
                .SingleOrDefaultAsync(s => s.Id == query.SessionId, ct) is not { } session)
        {
            return IepErrors.SessionNotFound;
        }

        return await records.ItemAsync(session, await records.ServiceOfAsync(session, ct), rights, ct);
    }
}

// ---- the start

/// <summary>Makes sessions run from now on, one or those of a group: all of them or none.</summary>
internal sealed class SessionStartWrites(
    IepDbContext db, SessionEditWrites edits, SessionGroupWrites groups, RunningSessionChecks running, BranchDateReads dates, TimeProvider clock)
{
    /// <param name="found">Planned ones, each found by <see cref="SessionEditWrites.FindToRecordAsync"/>, with the locks of their students.</param>
    /// <returns>Why none of them starts, with the session that is the reason when that is known; null when they were saved.</returns>
    public async Task<(Error Refusal, Guid? SessionId)?> StartAsync(IReadOnlyList<SessionToChange> found, CancellationToken ct)
    {
        SessionUse[] wanted = [.. found.Select(f => SessionUse.Of(f.Session, f.Rights.Student!.Id))];
        await running.LockAsync(wanted, ct);
        DateTimeOffset now = clock.GetUtcNow();
        if (await running.RefusalOfAsync(wanted, now, ct) is var (busy, sessionId))
        {
            return (busy, sessionId);
        }

        foreach (SessionToChange one in found)
        {
            one.Session.Start(await dates.TodayAsync(one.Rights.Student!, ct), edits.UserId, now);
            await groups.FollowHeldAsync(one.Session, ct);
            await edits.LogStatusAsync(one, IepHistoryKind.SessionStarted, SessionStatus.Planned, ct);
        }

        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException ex) when (RunningSessionChecks.RefusalOf(ex) is { } late)
        {
            return (late, null);
        }
    }
}

internal sealed class StartSessionHandler(SessionEditWrites edits, SessionStartWrites starts, SessionGroupWrites groups, BranchDateReads dates)
    : ICommandHandler<StartSessionCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(StartSessionCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToRecordAsync(command.SessionId, command.ExpectedVersion, s => s.StartRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (!command.AlreadyHeld)
        {
            return await starts.StartAsync([found.Value!], ct) is var (refusal, _) ? refusal : await edits.SaveAsync(found.Value!, ct);
        }

        (Session session, _, StudentIepRights rights, _) = found.Value!;
        DateOnly today = await dates.TodayAsync(rights.Student!, ct);
        if (session.EnterAsHeldRefusal(today) is { } early)
        {
            return early;
        }

        session.EnterAsHeld(today, edits.UserId);
        await groups.FollowHeldAsync(session, ct);
        await edits.LogStatusAsync(found.Value, IepHistoryKind.SessionStarted, SessionStatus.Planned, ct);
        return await edits.SaveAsync(found.Value, ct);
    }
}

/// <summary>It does not bring the service to its total, which can be lower by now: the next edit of the service does.</summary>
internal sealed class UndoSessionStartHandler(IepDbContext db, SessionBackWrites back, SessionEditWrites edits)
    : ICommandHandler<UndoSessionStartCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(UndoSessionStartCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await back.FindAsync(command.SessionId, command.ExpectedVersion, s => s.UndoStartRefusal, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (await db.SessionFiles.Where(SessionFile.IsThere).AnyAsync(f => f.SessionId == command.SessionId, ct))
        {
            return IepErrors.SessionHasRecord;
        }

        await back.PlanAgainAsync(found.Value!, (session, service, today) => session.UndoStart(service, today), ct);
        await edits.LogStatusAsync(found.Value!, IepHistoryKind.SessionStartUndone, SessionStatus.Draft, ct);
        return await edits.SaveAsync(found.Value!, ct);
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

        // A page that forgets them is told, instead of saving none of the results.
        RuleFor(r => r.Results).NotNull();
        RuleFor(r => r.Results).Must(r => r is null || r.All(v => v is not null) && r.DistinctBy(v => v.ObjectiveId).Count() == r.Count)
            .WithErrorCode(ValidationErrorCodes.Invalid);
        RuleForEach(r => r.Results).SetValidator(new SessionResultValuesValidator());
        RuleFor(r => r.Answers).Must(a => a is null || a.All(v => v is not null) && a.DistinctBy(v => v.QuestionId).Count() == a.Count)
            .WithErrorCode(ValidationErrorCodes.Invalid);
        RuleForEach(r => r.Answers).SetValidator(new SessionAnswerValuesValidator());
    }
}

internal sealed class SessionAnswerValuesValidator : AbstractValidator<SessionAnswerValues>
{
    public SessionAnswerValuesValidator()
    {
        RuleFor(v => v.QuestionId).NotNull();
        RuleFor(v => v.Answer).MaximumLength(Written.NoteMaxLength);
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
        if ((found.Value!.IsRecordChanged || hasStopped) && edits.SetRecorder(found.Value.Session))
        {
            await edits.LogNameAsync(found.Value, IepHistoryKind.SessionRecorded, ct);
        }

        return await edits.SaveAsync(found.Value, ct);
    }
}

// ---- the signature

internal sealed class SignSessionValidator : SessionRecordValidator<SignSessionCommand>;

internal sealed class SignSessionHandler(SessionEditWrites edits) : ICommandHandler<SignSessionCommand, IepSessionRecord>
{
    public Task<Result<IepSessionRecord>> HandleAsync(SignSessionCommand command, CancellationToken ct = default) =>
        edits.FinishAsync(command, s => s.SignRefusal, mayMiss: command.FinishLater, IepHistoryKind.SessionSigned, (s, form, by, now) => s.Sign(form, by, now), ct);
}

internal sealed class CompleteSessionValidator : SessionRecordValidator<CompleteSessionCommand>;

internal sealed class CompleteSessionHandler(SessionEditWrites edits) : ICommandHandler<CompleteSessionCommand, IepSessionRecord>
{
    public Task<Result<IepSessionRecord>> HandleAsync(CompleteSessionCommand command, CancellationToken ct = default) =>
        edits.FinishAsync(
            command, s => s.CompleteRefusal, mayMiss: false, IepHistoryKind.SessionCompleted, (s, form, by, now) => s.Complete(form, by, now), ct);
}
