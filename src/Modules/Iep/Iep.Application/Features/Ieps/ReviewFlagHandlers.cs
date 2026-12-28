using BuildingBlocks.Events;
using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notifications.Contracts;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

internal sealed class ReviewFlagReads(IepDbContext db)
{
    /// <summary>The open flags by objective, each objective with those of both rules. On an IEP that is not Active they say nothing.</summary>
    public async Task<ILookup<Guid, ReviewFlag>> OpenOfAsync(IndividualPlan iep, CancellationToken ct)
    {
        Guid[] objectives = iep.Status == IepStatus.Active ? [.. iep.Objectives.Select(o => o.Id)] : [];
        return (await db.ReviewFlags.AsNoTracking().Where(ReviewFlag.Open).Where(f => objectives.Contains(f.ObjectiveId))
            .OrderBy(f => f.RaisedAt).ThenBy(f => f.Kind).ToListAsync(ct)).ToLookup(f => f.ObjectiveId);
    }

    /// <summary>The open flags of one objective, to change.</summary>
    public async Task<IReadOnlyList<ReviewFlag>> FindAllOpenAsync(Guid objectiveId, CancellationToken ct) =>
        await db.ReviewFlags.Where(ReviewFlag.Open).Where(f => f.ObjectiveId == objectiveId).OrderBy(f => f.RaisedAt).ThenBy(f => f.Kind).ToListAsync(ct);

    /// <summary>A flag that somebody answers or dismisses. Of two at once, the second finds what the first did.</summary>
    public async Task<Result<ReviewFlag>> FindOpenAsync(Guid objectiveId, Guid flagId, CancellationToken ct) =>
        await db.ReviewFlags.SingleOrDefaultAsync(f => f.Id == flagId && f.ObjectiveId == objectiveId, ct) is not { } flag ? IepErrors.ReviewFlagNotFound
            : flag.IsOpen ? flag : IepErrors.ReviewFlagClosed;
}

/// <summary>The one place where flags are raised, clear by themselves, and wait again after an answer or no longer do. Whoever calls it has the lock of the student's IEPs, and saves what it changes.</summary>
internal sealed class ReviewFlagWrites(
    IepDbContext db, ProgressReads progress, IStudentDirectory students, BranchDateReads dates, TimeProvider clock)
{
    /// <summary>For every objective of the IEP: after a change of the rules, after a reopening, and when time has passed.</summary>
    /// <param name="iep">With its objectives.</param>
    /// <param name="tellAgain">What was told of the flags was handled by the end of the IEP. It is reopened, so those that wait are told once more.</param>
    public async Task FollowAllAsync(IndividualPlan iep, CancellationToken ct, bool tellAgain = false) =>
        await FollowAsync(iep, iep.Objectives, await progress.OfAsync(iep.Objectives, ct), ct, tellAgain);

    /// <param name="iep">Only to read.</param>
    /// <param name="now">The progress of each of the objectives.</param>
    public async Task FollowAsync(
        IndividualPlan iep, IReadOnlyCollection<IepObjective> objectives, IReadOnlyDictionary<Guid, ObjectiveProgress> now, CancellationToken ct,
        bool tellAgain = false)
    {
        if (iep.Status != IepStatus.Active)
        {
            return;
        }

        Guid[] ids = [.. objectives.Select(o => o.Id)];

        // Also those that are closed: from an answer or a dismissal on, the rule counts anew.
        ILookup<(Guid, ReviewFlagKind), ReviewFlag> all = (await db.ReviewFlags.Where(f => ids.Contains(f.ObjectiveId)).ToListAsync(ct))
            .ToLookup(f => (f.ObjectiveId, f.Kind));
        BranchClock there = await dates.ClockAsync((await students.GetAsync([iep.StudentId], ct)).Single(), ct);
        IReadOnlyDictionary<Guid, DateOnly?> lastHeld = await LastHeldAsync(ids, there, ct);
        foreach (IepObjective objective in objectives)
        {
            ReviewRules rules = RulesOf(iep, objective, there);
            foreach (ReviewFlagKind kind in Enum.GetValues<ReviewFlagKind>())
            {
                ReviewFlag[] own = [.. all[(objective.Id, kind)]];
                if (ReviewFlag.Follow(objective.Id, kind, own, HoldsSince, clock.GetUtcNow()) is { } changed)
                {
                    if (!own.Contains(changed))
                    {
                        db.ReviewFlags.Add(changed);
                    }

                    Tell(iep, changed);
                }
                else if (tellAgain && Array.Find(own, f => f.IsWaiting) is { } waiting)
                {
                    Tell(iep, waiting);
                }

                bool HoldsSince(DateTimeOffset? moment) => objective.CanNeedReview && rules.Holds(
                    kind, now[objective.Id], lastHeld.GetValueOrDefault(objective.Id), moment is { } at ? new CountsAnew(at, BranchDateReads.DateIn(there.Zone, at)) : null,
                    there.Today);
            }
        }
    }

    /// <summary>By objective, the day of the last session in which it was worked on, whatever the result counts for. One that is Incomplete because its held date
    /// is missing counts from the day on which it was signed: it took place by then.</summary>
    private async Task<IReadOnlyDictionary<Guid, DateOnly?>> LastHeldAsync(Guid[] objectiveIds, BranchClock there, CancellationToken ct) => (await db.SessionResults
        .Where(r => objectiveIds.Contains(r.ObjectiveId))
        .Join(db.Sessions.Where(Session.WasHeld), r => r.SessionId, s => s.Id, (r, s) => new { r.ObjectiveId, s.HeldDate, s.SignedAt })
        .GroupBy(r => r.ObjectiveId)
        .Select(o => new { Id = o.Key, Held = o.Max(r => r.HeldDate), Signed = o.Max(r => r.HeldDate == null ? r.SignedAt : null) }).ToListAsync(ct))
        .ToDictionary(o => o.Id, o => new[] { o.Held, there.DateOf(o.Signed) }.Max());

    private static ReviewRules RulesOf(IndividualPlan iep, IepObjective objective, BranchClock there)
    {
        DateOnly since = there.DateOf(objective.WorkedOnSince)!.Value;
        return new ReviewRules(
            iep.SessionsWithoutImprovement, iep.DaysWithoutSession, since > iep.StartDate!.Value ? since : iep.StartDate.Value,
            new[] { there.DateOf(iep.ReopenedAt), objective.ReopenedOn }.Max());
    }

    private void Tell(IndividualPlan iep, ReviewFlag flag) => db.Outbox().Enqueue(new ReviewFlagChanged(
        Guid.CreateVersion7(), clock.GetUtcNow(), iep.Id, iep.StudentId, flag.ObjectiveId, flag.Id, flag.IsWaiting));
}

// ---- when time has passed

/// <summary>Flags the objectives that had no session for as many days as their IEP says. Everything else that can raise or clear a flag is followed when it happens.
/// Only for an applicant or an enrolled student. Each IEP is a command of its own, which looks again after the lock: a second run or a second host finds the
/// flag, and one that fails holds up no other.</summary>
internal sealed partial class ReviewFlagsJob(
    IepDbContext db, IStudentDirectory students, IServiceScopeFactory scopes, TimeProvider clock, ILogger<ReviewFlagsJob> logger) : IPeriodicJob
{
    public string Name => "iep.review-flags";

    public async Task RunAsync(CancellationToken ct)
    {
        // It asks for the same moments as the rule. Which day a moment was in the branch is not known here, so it can take in some a day early. The command
        // decides.
        DateTimeOffset now = clock.GetUtcNow();
        DateOnly latest = BranchDateReads.LatestDate(now);
        IQueryable<ReviewFlag> waiting = db.ReviewFlags.Where(ReviewFlag.Waiting).Where(f => f.Kind == ReviewFlagKind.NoSession);
        IQueryable<ReviewFlag> kept = db.ReviewFlags.Where(f => f.Kind == ReviewFlagKind.NoSession);
        var held = db.SessionResults.Join(
            db.Sessions.Where(Session.WasHeld), r => r.SessionId, s => s.Id, (r, s) => new { r.ObjectiveId, On = s.HeldDate, SignedAt = s.SignedAt!.Value });
        var due = await db.Ieps
            .Where(i => i.Status == IepStatus.Active && i.StartDate!.Value.AddDays(i.DaysWithoutSession!.Value) <= latest
                && (i.ReopenedAt == null || i.ReopenedAt.Value.AddDays(i.DaysWithoutSession.Value - 1) <= now)
                && i.Objectives.Any(o => (o.Status == IepObjectiveStatus.NotStarted || o.Status == IepObjectiveStatus.InProgress)
                    && (o.OwnText == null || o.OwnText == OwnTextState.Approved)
                    && (o.ReopenedOn == null || o.ReopenedOn.Value.AddDays(i.DaysWithoutSession.Value) <= latest)
                    && !waiting.Any(f => f.ObjectiveId == o.Id)
                    && !kept.Any(f => f.ObjectiveId == o.Id && (f.DismissedAt!.Value.AddDays(i.DaysWithoutSession.Value - 1) > now
                        || f.AnsweredAt!.Value.AddDays(i.DaysWithoutSession.Value - 1) > now))
                    && !held.Any(h => h.ObjectiveId == o.Id && (h.On!.Value.AddDays(i.DaysWithoutSession.Value) > latest
                        || h.On == null && h.SignedAt.AddDays(i.DaysWithoutSession.Value - 1) > now))
                    && (held.Any(h => h.ObjectiveId == o.Id) || o.AddedAt.AddDays(i.DaysWithoutSession.Value - 1) <= now
                        && (o.OwnText == null || o.DecidedAt!.Value.AddDays(i.DaysWithoutSession.Value - 1) <= now))))
            .Select(i => new { i.Id, i.StudentId }).ToListAsync(ct);
        var atSchool = (await students.GetAsync(due.Select(i => i.StudentId), ct)).Where(s => s.IsApplicantOrEnrolled).Select(s => s.Id).ToHashSet();
        foreach (var iep in due.Where(i => atSchool.Contains(i.StudentId)))
        {
            try
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICommandHandler<FollowReviewFlagsCommand>>().HandleAsync(new FollowReviewFlagsCommand(iep.Id), ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                LogFailed(logger, iep.Id, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Looking for objectives that need review on IEP {IepId} failed; it is tried again on the next run.")]
    private static partial void LogFailed(ILogger logger, Guid iepId, Exception exception);
}

/// <summary>Nobody asks for it over HTTP, so it is not in the Contracts.</summary>
internal sealed record FollowReviewFlagsCommand(Guid IepId) : ICommand;

internal sealed class FollowReviewFlagsHandler(IepDbContext db, ReviewFlagWrites flags) : ICommandHandler<FollowReviewFlagsCommand>
{
    public async Task<Result> HandleAsync(FollowReviewFlagsCommand command, CancellationToken ct = default)
    {
        Guid studentId = await db.Ieps.Where(i => i.Id == command.IepId).Select(i => i.StudentId).SingleAsync(ct);
        await db.Database.LockAsync(IepLocks.Student, studentId, ct);
        await flags.FollowAllAsync(await db.Ieps.Include(i => i.Objectives).SingleAsync(i => i.Id == command.IepId, ct), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---- what a person does about it

/// <summary>What an answer and a dismissal share: who may, which flag it is, and the line in the history.</summary>
internal sealed class ReviewFlagNoteWrites(IepEditWrites edits, ReviewFlagReads flags)
{
    /// <param name="note">Puts the note on the flag of the objective, by whom and when.</param>
    public async Task<Result<IepItem>> SaveAsync(
        Guid iepId, Guid objectiveId, Guid flagId, uint? expectedVersion, IepHistoryKind kind,
        Func<ReviewFlag, IepObjective, Guid, DateTimeOffset, IReadOnlyList<IepChange>> note, CancellationToken ct)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(iepId, objectiveId, expectedVersion, supervisorOnly: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Result<ReviewFlag> flag = await flags.FindOpenAsync(objectiveId, flagId, ct);
        return flag.IsFailure ? flag.Error
            : await edits.SaveAsync(found.Value!.In, kind, (i, now) => i.Changed(note(flag.Value!, found.Value.Objective, edits.UserId, now), now), ct);
    }
}

internal sealed class AnswerReviewFlagValidator : AbstractValidator<AnswerReviewFlagCommand>
{
    public AnswerReviewFlagValidator() => RuleFor(c => c.Note).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class AnswerReviewFlagHandler(ReviewFlagNoteWrites notes) : ICommandHandler<AnswerReviewFlagCommand, IepItem>
{
    public Task<Result<IepItem>> HandleAsync(AnswerReviewFlagCommand command, CancellationToken ct = default) => notes.SaveAsync(
        command.Id, command.ObjectiveId, command.FlagId, command.ExpectedVersion, IepHistoryKind.ReviewFlagAnswered,
        (flag, objective, by, now) => flag.Answer(objective, command.Note!.Trim(), by, now), ct);
}

internal sealed class DismissReviewFlagValidator : AbstractValidator<DismissReviewFlagCommand>
{
    public DismissReviewFlagValidator() => RuleFor(c => c.Note).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class DismissReviewFlagHandler(ReviewFlagNoteWrites notes) : ICommandHandler<DismissReviewFlagCommand, IepItem>
{
    public Task<Result<IepItem>> HandleAsync(DismissReviewFlagCommand command, CancellationToken ct = default) => notes.SaveAsync(
        command.Id, command.ObjectiveId, command.FlagId, command.ExpectedVersion, IepHistoryKind.ReviewFlagDismissed,
        (flag, objective, by, now) => flag.Dismiss(objective, command.Note!.Trim(), by, now), ct);
}

// ---- what is told

/// <summary>Tells the Supervisors of the student's branch and who is responsible for the objective, also who held the session that raised it: the rule did, and
/// not they. Not when it was answered by now or is no longer open. What was told of a flag that does not wait is handled.</summary>
internal sealed class ReviewFlagNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<ReviewFlagChanged>
{
    public async Task HandleAsync(ReviewFlagChanged e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkReviewFlagsAsync(e.IepId, e.IsRaised ? e.FlagId : null, ct);
        if (e.IsRaised && await work.ReviewFlagsToAnswer(e.IepId).SingleOrDefaultAsync(f => f.Id == e.FlagId, ct) is { } flag)
        {
            Guid? responsible = await db.Objectives.Where(o => o.Id == flag.ObjectiveId).Select(o => o.ResponsibleId).SingleAsync(ct);
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, KeyOf(flag.Kind), null, ct, subjectId: flag.Id, also: responsible);
        }
    }

    public static string KeyOf(ReviewFlagKind kind) =>
        kind == ReviewFlagKind.NoImprovement ? NotificationTemplateKeys.IepNoImprovement : NotificationTemplateKeys.IepNoSession;
}
