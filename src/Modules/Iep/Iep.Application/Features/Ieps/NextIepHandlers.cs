using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>What the caller can do with an IEP beside editing and ending it.</summary>
internal sealed record IepSteps(bool CanPrepareNext, bool CanReopen, bool CanDelete);

/// <summary>Whether the next IEP can be prepared from one, whether it can be reopened, and whether it can be deleted. The answers that offer it and
/// the commands that do it go by the same rules.</summary>
internal sealed class IepStepReads(IepDbContext db)
{
    // What keeps a Draft from being deleted. The names are sent.
    private const string Attachment = "Attachment";
    private const string Review = "Review";
    private const string Session = "Session";

    /// <summary>Every IEP of the student, without its parts.</summary>
    public Task<List<IndividualPlan>> AllOfAsync(Guid studentId, CancellationToken ct) =>
        db.Ieps.AsNoTracking().Where(i => i.StudentId == studentId).ToListAsync(ct);

    /// <summary>By the id of the IEP.</summary>
    /// <param name="all">Every IEP of the student.</param>
    public async Task<IReadOnlyDictionary<Guid, IepSteps>> OfAsync(StudentIepRights access, IReadOnlyCollection<IndividualPlan> all, CancellationToken ct)
    {
        bool may = access.Right == IepRight.Change;
        Guid? deletable = may && all.SingleOrDefault(i => i.Status == IepStatus.Draft) is { } draft && (await WhatKeepsAsync(draft.Id, ct)).Count == 0
            ? draft.Id : null;
        return all.ToDictionary(i => i.Id, i => new IepSteps(
            may && RefusalToPrepare(i, access.Student!, all) is null, may && RefusalToReopen(i, access.Student!, all) is null, i.Id == deletable));
    }

    /// <param name="all">Every IEP of the student.</param>
    public static Error? RefusalToPrepare(IndividualPlan iep, StudentSummary student, IReadOnlyCollection<IndividualPlan> all) =>
        iep.Status != IepStatus.Active ? IepErrors.PrepareFromActiveOnly
            : all.SingleOrDefault(i => i.Status == IepStatus.Draft) is { } draft ? IepErrors.DraftExists(draft.Id)
            : student.IsApplicantOrEnrolled ? null : IepErrors.StudentLeft;

    /// <summary>A Draft beside it is not in the way: it stands beside an Active IEP. One that was cancelled as a Draft never passed the checks of an
    /// activation, so it does not become Active by this.</summary>
    /// <param name="all">Every IEP of the student.</param>
    public static Error? RefusalToReopen(IndividualPlan iep, StudentSummary student, IReadOnlyCollection<IndividualPlan> all) =>
        iep.IsOpen ? IepErrors.ReopenEndedOnly
            : iep.StartDate is null ? IepErrors.ReopenNeverActive
            : all.SingleOrDefault(i => i.Status == IepStatus.Active) is { } active ? IepErrors.AnotherIsActive(active.Id)
            : student.IsApplicantOrEnrolled ? null : IepErrors.StudentLeft;

    /// <summary>What the Draft has that is not deleted with it, by name: an attachment, also one that was replaced, a review or a session. This is the
    /// one place for it. No route gives a Draft one of the last two.</summary>
    public async Task<IReadOnlyList<string>> WhatKeepsAsync(Guid iepId, CancellationToken ct)
    {
        List<string> keeps = [];
        if (await db.ClassTimetables.AnyAsync(f => f.IepId == iepId, ct) || await db.MeetingCopies.AnyAsync(f => f.IepId == iepId, ct)
            || await db.ReviewFiles.AnyAsync(f => f.IepId == iepId, ct))
        {
            keeps.Add(Attachment);
        }

        if (await db.Reviews.AnyAsync(r => r.IepId == iepId, ct))
        {
            keeps.Add(Review);
        }

        if (await db.Sessions.OfIep(db, iepId).AnyAsync(ct))
        {
            keeps.Add(Session);
        }

        return keeps;
    }
}

/// <summary>Reads the current IEP and changes nothing on it: it has no line in its history by this, and nobody is told about it.</summary>
internal sealed class PrepareNextIepHandler(
    IepDbContext db, IepEditWrites edits, IepStepReads steps, DraftIepWrites drafts, IepReads ieps, TimeProvider clock) : ICommandHandler<PrepareNextIepCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(PrepareNextIepCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IndividualPlan current, StudentIepRights rights) = (found.Value!.Iep, found.Value.Rights);
        if (IepStepReads.RefusalToPrepare(current, rights.Student!, await steps.AllOfAsync(current.StudentId, ct)) is { } refusal)
        {
            return refusal;
        }

        Guid made = await drafts.AddNextAsync(current, rights.Student!, edits.UserId, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return await ieps.ItemAsync(made, rights, ct);
    }
}

internal sealed class GetIepNewDraftHandler(IepAccess access, IepStepReads steps, NextStepReads next) : IQueryHandler<GetIepNewDraftQuery, IepNewDraft>
{
    public async Task<Result<IepNewDraft>> HandleAsync(GetIepNewDraftQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToStudentAsync(query.StudentId, ct);
        return rights.Right == IepRight.None
            ? IepErrors.StudentNotFound
            : new IepNewDraft(rights.Right == IepRight.Change
                && (await next.DiagnosisForDraftAsync(rights.Student!, await steps.AllOfAsync(query.StudentId, ct), ct)).IsSuccess);
    }
}

// ---- the objectives that go on

internal sealed class GetIepCarryOverHandler(IepDbContext db, IepAccess access, CarryOverReads carryOver, CareTeamReads careTeams, IepReads ieps)
    : IQueryHandler<GetIepCarryOverQuery, IepCarryOver>
{
    public async Task<Result<IepCarryOver>> HandleAsync(GetIepCarryOverQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (IepAccess.RefusalOf(rights, rights.Right == IepRight.Change) is { } refusal)
        {
            return refusal;
        }

        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Objectives).SingleAsync(i => i.Id == query.Id, ct);
        if (iep.Status != IepStatus.Draft)
        {
            return IepErrors.CarryOverOnDraftOnly;
        }

        if (await carryOver.EarlierWithObjectivesAsync(iep, ct) is not { } earlier)
        {
            return IepErrors.NothingToCarryOver;
        }

        IReadOnlyList<IepObjective> offered = [.. IepReads.InOrder(earlier.ObjectivesToCarry())];
        IReadOnlyDictionary<Guid, StartingBaseline> baselines = await carryOver.BaselinesAsync(offered, ct);
        IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(rights.Student!, ct);
        IReadOnlyDictionary<Guid, IepPerson> people =
            await ieps.PeopleAsync(offered.SelectMany(o => new[] { o.ResponsibleId, o.StoppedBy }).OfType<Guid>(), ct);
        return new IepCarryOver(IepReads.PreparedFromOf(earlier), iep.ObjectivesChosenAt, [.. offered.Select(ItemOf)]);

        IepObjectiveToCarry ItemOf(IepObjective o)
        {
            IepGoal goal = earlier.Goals.Single(g => g.Id == o.GoalId);
            StartingBaseline baseline = baselines[o.Id];
            Guid? taken = iep.TakenFrom(o)?.Id;
            return new IepObjectiveToCarry(
                o.Id, new IepText(o.PerformanceAr, o.PerformanceEn), new IepText(o.ConditionAr, o.ConditionEn), new IepText(o.CriterionAr, o.CriterionEn),
                IepReads.Entry(goal.Domain), goal.Subject is { } subject ? IepReads.Entry(subject) : null, o.Status.ToString(),
                o.StoppedBy is { } by ? new IepObjectiveStop(o.StopReason!, people[by], o.StoppedAt!.Value) : null,
                IsTicked: taken is null && o.Status != IepObjectiveStatus.Stopped, o.MeasurementType.ToString(),
                IepReads.TextOf(o.UnitAr, o.UnitEn), o.Direction, o.Target, baseline.Value, baseline.On,
                o.ResponsibleId is { } responsible && careTeam.Contains(responsible) ? people[responsible] : null,
                [.. earlier.PointsOf(o).Select(p => new IepText(p.NameAr, p.NameEn))], taken);
        }
    }
}

internal sealed class CarryObjectivesOverValidator : AbstractValidator<CarryObjectivesOverCommand>
{
    public CarryObjectivesOverValidator() => RuleFor(c => c.ObjectiveIds).NotNull();
}

/// <summary>The earlier IEP is read after the lock, as it is now: an objective that was mastered since the offer was shown is refused.</summary>
internal sealed class CarryObjectivesOverHandler(IepEditWrites edits, CarryOverReads carryOver, CareTeamReads careTeams, TimeProvider clock)
    : ICommandHandler<CarryObjectivesOverCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(CarryObjectivesOverCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct, IepErrors.CarryOverOnDraftOnly);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        if (await carryOver.EarlierWithObjectivesAsync(iep, ct) is not { } earlier)
        {
            return IepErrors.NothingToCarryOver;
        }

        List<IepObjective> chosen = [];
        foreach (Guid id in command.ObjectiveIds!.Distinct())
        {
            if (earlier.Objectives.SingleOrDefault(o => o.Id == id) is not { } objective)
            {
                return IepErrors.ObjectiveNotFound;
            }

            if (RefusalOf(iep, earlier, objective) is { } refusal)
            {
                return refusal;
            }

            chosen.Add(objective);
        }

        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyDictionary<Guid, StartingBaseline> baselines = await carryOver.BaselinesAsync(chosen, ct);
        IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(found.Value.Rights.Student!, ct);
        bool isFirst = iep.ChooseObjectives(now);
        List<IepChange> changes = [];
        foreach (IepObjective objective in chosen)
        {
            changes.AddRange(iep.TakeObjective(
                earlier, objective, baselines[objective.Id],
                objective.ResponsibleId is { } responsible && careTeam.Contains(responsible) ? responsible : null, now));
        }

        return isFirst || changes.Count > 0
            ? await edits.SaveAsync(found.Value, IepHistoryKind.ObjectivesCarriedOver, changes, now, ct)
            : await edits.ItemAsync(found.Value, ct);
    }

    private static Error? RefusalOf(IndividualPlan iep, IndividualPlan earlier, IepObjective objective) =>
        objective.IsPending ? IepErrors.PendingNotCarriedOver
            : objective.Status == IepObjectiveStatus.Mastered ? IepErrors.MasteredNotCarriedOver
            : earlier.IsReplaced(objective) ? IepErrors.ReplacedNotCarriedOver
            : iep.TakenFrom(objective) is not null ? IepErrors.ObjectiveAlreadyAdded
            : null;
}
