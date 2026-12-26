using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts.EducationalDiagnoses;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class GetIepObjectiveOfferHandler(IepDbContext db, IepAccess access, ObjectiveOfferReads offers, IDefinitionDirectory definitions)
    : IQueryHandler<GetIepObjectiveOfferQuery, IepObjectiveOffer>
{
    public async Task<Result<IepObjectiveOffer>> HandleAsync(GetIepObjectiveOfferQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (!rights.MayAddObjective)
        {
            return rights.Right == IepRight.None ? IepErrors.IepNotFound : IepErrors.IepSupervisorOnly;
        }

        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Points).Include(i => i.Objectives).AsSplitQuery().SingleAsync(i => i.Id == query.Id, ct);
        Result<IReadOnlyList<IepPoint>> points = PickedPoints.Of(iep, query.PointIds, null);
        if (points.IsFailure)
        {
            return points.Error;
        }

        OfferedObjective[] offered =
        [
            .. (await offers.OfAsync(iep.StudentId, [.. iep.Points.Select(p => p.SkillItemId)], ct)).Where(o =>
                points.Value!.Count > 0 ? PickedPoints.AreLinkedTo(points.Value, o) : iep.ObjectiveWith(o.Objective.Id) is not null || !IsForTakenPointsOnly(iep, o)),
        ];
        var subjects = (await definitions.GetManyAsync(offered.Select(o => o.Objective.Goal.SubjectId).OfType<Guid>().Distinct(), ct))
            .ToDictionary(d => d.Id, d => new IepEntry(d.Id, d.Code, d.NameAr, d.NameEn));
        ILookup<bool, OfferedIepObjective> byAge = offered.ToLookup(o => FitsAgeRange(o, iep.AgeRangeId), o => ItemOf(iep, o, subjects));
        return new IepObjectiveOffer([.. byAge[true]], byAge[false].Count(), [.. byAge[false]]);
    }

    /// <summary>Its skill items have an objective on the IEP, and get no second one.</summary>
    private static bool IsForTakenPointsOnly(IndividualPlan iep, OfferedObjective offered)
    {
        IepPoint[] linked = [.. iep.Points.Where(p => offered.SkillItemIds.Contains(p.SkillItemId))];
        return linked.Length > 0 && !linked.Any(iep.IsFree);
    }

    private static bool FitsAgeRange(OfferedObjective offered, Guid? ageRangeId) =>
        offered.Objective.AgeRanges is { Count: 0 } || offered.Objective.AgeRanges.Any(r => r.Id == ageRangeId);

    private static OfferedIepObjective ItemOf(IndividualPlan iep, OfferedObjective offered, IReadOnlyDictionary<Guid, IepEntry> subjects)
    {
        SkillItemObjective o = offered.Objective;
        return new OfferedIepObjective(
            o.Id, o.Code, Text(o.Performance), Text(o.Condition), Text(o.Criterion), Entry(o.Goal.Domain),
            o.Goal.SubjectId is { } subject ? subjects.GetValueOrDefault(subject) : null, o.MeasurementType, o.Target ?? offered.Quantity?.Target,
            o.MasteryRule is { } rule ? new IepMasteryRule(rule.Sessions, rule.Consecutive) : null, o.SuggestedStrategy is { } strategy ? Entry(strategy) : null,
            o.SuggestedFamilyActivity is { } activity ? Text(activity) : null, [.. offered.SourceDiagnoses.Select(Entry)], [.. o.AgeRanges.Select(Entry)],
            [.. IndividualPlan.InOrder(iep.Points.Where(p => offered.SkillItemIds.Contains(p.SkillItemId) && iep.IsFree(p))).Select(p => p.Id)],
            iep.ObjectiveWith(o.Id)?.Id);
    }

    private static IepText Text(LocalizedText text) => new(text.Ar, text.En);

    private static IepEntry Entry(EntryName name) => new(name.Id, name.Code, name.NameAr, name.NameEn);

    private static IepEntry Entry(LinkedAgeRange range) => new(range.Id, range.Code, range.NameAr, range.NameEn);
}

/// <summary>The points somebody names for an objective.</summary>
internal static class PickedPoints
{
    /// <summary>Those of the IEP that can get this objective, the most important first.</summary>
    /// <param name="objective">The one that may have them already; null for a new one.</param>
    public static Result<IReadOnlyList<IepPoint>> Of(IndividualPlan iep, IReadOnlyList<Guid> ids, IepObjective? objective)
    {
        Guid[] asked = [.. ids.Distinct()];
        IReadOnlyList<IepPoint> points = IndividualPlan.InOrder(iep.Points.Where(p => asked.Contains(p.Id)));
        return points.Count != asked.Length ? IepErrors.PointNotFound
            : points.Any(p => !iep.IsFree(p) && p.ObjectiveId != objective?.Id) ? IepErrors.PointHasObjective
            : Result.Success(points);
    }

    public static bool AreLinkedTo(IReadOnlyList<IepPoint> points, OfferedObjective offered) => points.All(p => offered.SkillItemIds.Contains(p.SkillItemId));
}

internal sealed class AddIepObjectiveValidator : AbstractValidator<AddIepObjectiveCommand>
{
    public AddIepObjectiveValidator()
    {
        RuleFor(c => c.ObjectiveId).NotNull();
        RuleFor(c => c.PointIds).NotNull();
    }
}

internal sealed class AddIepObjectiveHandler(
    IepEditWrites edits, ObjectiveOfferReads offers, IPickedEntryDirectory picked, IDefinitionDirectory definitions, CareTeamReads careTeams,
    IApprovedDiagnosisDirectory diagnoses) : ICommandHandler<AddIepObjectiveCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddIepObjectiveCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindToAddObjectiveAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        if (iep.ObjectiveWith(command.ObjectiveId!.Value) is not null)
        {
            return IepErrors.ObjectiveAlreadyAdded;
        }

        Result<IReadOnlyList<IepPoint>> points = PickedPoints.Of(iep, command.PointIds!, null);
        if (points.IsFailure)
        {
            return points.Error;
        }

        if (await KeepAsync(iep, command.ObjectiveId.Value, ct) is not { } offered)
        {
            return IepErrors.ObjectiveNotOffered;
        }

        IReadOnlyList<IepPoint> covered = points.Value!;
        if (RefusalOf(iep, offered, covered) is { } refusal)
        {
            return refusal;
        }

        IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(found.Value.Rights.Student!, ct);
        Guid? responsible = covered.Select(p => (Guid?)p.AuthorId).FirstOrDefault(a => careTeam.Contains(a!.Value)) ?? found.Value.Rights.MemberId;
        PickedObjective objective = ObjectiveOfferReads.Picked(
            offered, await ChecklistRuleAsync(iep, covered, ct), new MasteryRule(iep.MasterySessions, iep.MasteryConsecutive));
        ObjectiveGoal goal = offered.Objective.Goal;
        PickedEntry? subject = goal.SubjectId is { } id && await definitions.GetAsync(id, ct) is { } known
            ? new PickedEntry(known.Id, known.Code, known.NameAr, known.NameEn) : null;
        return await edits.SaveAsync(
            found.Value, IepHistoryKind.ObjectiveAdded,
            (i, now) => i.PickObjective(objective, ObjectiveOfferReads.Entry(goal.Domain), subject, covered, responsible, now), ct);
    }

    /// <summary>The objective as it is offered, of any age, once nothing that the IEP takes from it can be deleted until the IEP is
    /// saved; null when it is not offered.</summary>
    private async Task<OfferedObjective?> KeepAsync(IndividualPlan iep, Guid objectiveId, CancellationToken ct)
    {
        while (true)
        {
            OfferedObjective? offered = (await offers.OfAsync(iep.StudentId, [.. iep.Points.Select(p => p.SkillItemId)], ct))
                .SingleOrDefault(o => o.Objective.Id == objectiveId);
            HashSet<Guid> ids = offered is null ? [] : [.. ObjectiveOfferReads.IdsOf(offered)];
            if (offered is null || (await picked.KeepAsync(ids, ct)).Count == ids.Count)
            {
                return offered;
            }
        }
    }

    /// <summary>Without points, it is only for what is no point of the IEP: a point that waits is named, and one that has an objective
    /// gets no second one.</summary>
    private static Error? RefusalOf(IndividualPlan iep, OfferedObjective offered, IReadOnlyList<IepPoint> covered)
    {
        if (covered.Count > 0)
        {
            return PickedPoints.AreLinkedTo(covered, offered) ? null : IepErrors.ObjectiveNotForPoints;
        }

        IepPoint[] linked = [.. iep.Points.Where(p => offered.SkillItemIds.Contains(p.SkillItemId))];
        return linked.Length == 0 ? null : linked.Any(iep.IsFree) ? IepErrors.ObjectivePointsNeeded : IepErrors.PointHasObjective;
    }

    /// <summary>That of the first point which came from a checklist.</summary>
    private async Task<MasteryRule?> ChecklistRuleAsync(IndividualPlan iep, IReadOnlyList<IepPoint> covered, CancellationToken ct)
    {
        if (covered.Count == 0)
        {
            return null;
        }

        ApprovedDiagnosis diagnosis = (await diagnoses.GetAsync([iep.EducationalDiagnosisId], ct)).Single();
        IReadOnlyDictionary<Guid, MasteryRule> rules = await offers.ChecklistRulesAsync(
            diagnosis.Sections.SelectMany(s => s.Items).Where(i => covered.Any(p => p.SkillItemId == i.SkillItemId)), ct);
        return covered.Select(p => rules.GetValueOrDefault(p.SkillItemId)).FirstOrDefault(r => r is not null);
    }
}

/// <summary>The limits are those of an objective in the catalog.</summary>
internal sealed class ChangeIepObjectiveValidator : AbstractValidator<ChangeIepObjectiveCommand>
{
    public ChangeIepObjectiveValidator()
    {
        RuleFor(c => c.Objective).NotNull();
        RuleFor(c => c.Objective!).SetValidator(new ValuesValidator()).When(c => c.Objective is not null);
    }

    private sealed class ValuesValidator : AbstractValidator<IepObjectiveValues>
    {
        private const int MaxUnitLength = 50;
        private const int MaxSessions = 100;
        private const int MaxAttempts = 1000;
        private const int MaxQuantity = 1_000_000;
        private const int HighestPriority = 999;

        public ValuesValidator()
        {
            RuleFor(v => v.MeasurementType).NotNull().Must(t => t is null || CatalogDefinitions.MeasurementTypes.Contains(t)).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(v => v.Target).NotNull();
            When(v => v.MeasurementType == CatalogDefinitions.RatingType, () =>
                RuleFor(v => v.Target).InclusiveBetween(CatalogDefinitions.LowestRating + 1, CatalogDefinitions.HighestRating)
                    .Must(t => t is null || t == decimal.Truncate(t.Value)).WithErrorCode(ValidationErrorCodes.Range));
            When(v => v.MeasurementType == CatalogDefinitions.QuantityType, () =>
            {
                RuleFor(v => v.Target).InclusiveBetween(0, MaxQuantity);
                RuleFor(v => v.Unit).NotNull();
                RuleFor(v => v.Unit!.Ar).NotEmpty().MaximumLength(MaxUnitLength).When(v => v.Unit is not null);
                RuleFor(v => v.Unit!.En).NotEmpty().MaximumLength(MaxUnitLength).When(v => v.Unit is not null);
                RuleFor(v => v.Direction).NotNull().Must(d => d is null || CatalogDefinitions.Directions.Contains(d)).WithErrorCode(ValidationErrorCodes.Invalid);
            }).Otherwise(() =>
            {
                RuleFor(v => v.Unit).Null();
                RuleFor(v => v.Direction).Null();
            });
            When(v => v.MeasurementType == CatalogDefinitions.PercentCorrectType, () =>
            {
                RuleFor(v => v.Target).GreaterThan(0).LessThanOrEqualTo(100);
                RuleFor(v => v.MinimumAttempts).InclusiveBetween(1, MaxAttempts);

                // With fewer trials than the minimum, no session would ever count.
                RuleFor(v => v.Trials).InclusiveBetween(1, MaxAttempts)
                    .Must((v, trials) => trials is null || trials >= (v.MinimumAttempts ?? IepObjective.DefaultMinimumAttempts)).WithErrorCode(ValidationErrorCodes.Range);
            }).Otherwise(() =>
            {
                RuleFor(v => v.Trials).Null();
                RuleFor(v => v.MinimumAttempts).Null();
            });
            RuleFor(v => v.MasteryRule).NotNull();
            RuleFor(v => v.MasteryRule!.Sessions).InclusiveBetween(1, MaxSessions).When(v => v.MasteryRule is not null);
            RuleFor(v => v.Priority).InclusiveBetween(1, HighestPriority);
            RuleFor(v => v.PointIds).NotNull();
        }
    }
}

internal sealed class ChangeIepObjectiveHandler(
    IepEditWrites edits, ISkillItemDirectory skillItems, IPickedEntryDirectory picked, IDefinitionDirectory definitions)
    : ICommandHandler<ChangeIepObjectiveCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeIepObjectiveCommand command, CancellationToken ct = default)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, supervisorOnly: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IndividualPlan iep, IepObjective objective) = (found.Value!.Iep, found.Value.Objective);
        IepObjectiveValues v = command.Objective!;
        Result<IReadOnlyList<IepPoint>> points = PickedPoints.Of(iep, v.PointIds!, objective);
        if (points.IsFailure)
        {
            return points.Error;
        }

        // What it covers already stays, also when the catalog has changed its links since.
        Guid[] added = [.. points.Value!.Where(p => p.ObjectiveId != objective.Id).Select(p => p.SkillItemId)];
        if (added.Length > 0
            && (await skillItems.GetObjectivesAsync(added, ct)).Count(i => i.Value.Any(o => o.Id == objective.CatalogObjectiveId)) != added.Length)
        {
            return IepErrors.ObjectiveNotForPoints;
        }

        PickedEntry? strategy = v.StrategyId is not { } id ? null : id == objective.StrategyId ? objective.Strategy : await StrategyAsync(id, ct);
        if (v.StrategyId is not null && strategy is null)
        {
            return IepErrors.StrategyNotOffered;
        }

        MeasurementType type = Enum.Parse<MeasurementType>(v.MeasurementType!);
        ObjectiveEdit next = new(
            type, v.Unit is { } unit ? new QuantityUnit(Written.OrNull(unit), v.Direction!) : null, v.Target!.Value,
            v.Trials, type == MeasurementType.PercentCorrect ? v.MinimumAttempts ?? IepObjective.DefaultMinimumAttempts : null,
            v.MasteryRule!.Sessions, v.MasteryRule.Consecutive, strategy, v.Priority);
        return await edits.SaveAsync(
            found.Value.In, IepHistoryKind.ObjectiveChanged, (i, now) => i.ChangeObjective(objective, next, points.Value!, now), ct);
    }

    /// <summary>First kept and then read: what is active now cannot be deleted before the IEP that has it is saved.</summary>
    private async Task<PickedEntry?> StrategyAsync(Guid id, CancellationToken ct)
    {
        await picked.KeepAsync([id], ct);
        return await definitions.GetAsync(id, ct) is { Type: CatalogDefinitions.TeachingStrategy, IsActive: true } s
            ? new PickedEntry(s.Id, s.Code, s.NameAr, s.NameEn) : null;
    }
}

internal sealed class ChangeResponsibleValidator : AbstractValidator<ChangeResponsibleCommand>
{
    public ChangeResponsibleValidator() => RuleFor(c => c.UserId).NotNull();
}

internal sealed class ChangeResponsibleHandler(IepEditWrites edits, CareTeamReads careTeams, IepReads ieps) : ICommandHandler<ChangeResponsibleCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeResponsibleCommand command, CancellationToken ct = default)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, supervisorOnly: true, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange iep, IepObjective objective) = found.Value!;
        Guid userId = command.UserId!.Value;
        if (!(await careTeams.WithAccessAsync(iep.Rights.Student!, ct)).Contains(userId))
        {
            return IepErrors.ResponsibleWithoutAccess;
        }

        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync([userId, .. new[] { objective.ResponsibleId }.OfType<Guid>()], ct);
        IepValue? before = objective.ResponsibleId is { } had ? NameOf(people[had]) : null;
        return await edits.SaveAsync(
            iep, IepHistoryKind.ResponsibleChanged, (i, now) => i.Changed(objective.GiveTo(userId, before, NameOf(people[userId])), now), ct);
    }

    private static IepValue NameOf(IepPerson person) => new(null, person.FullName, person.FullNameEn ?? person.FullName);
}

internal sealed class CorrectBaselineValidator : AbstractValidator<CorrectBaselineCommand>
{
    public CorrectBaselineValidator()
    {
        RuleFor(c => c.Baseline).NotNull();
        RuleFor(c => c.BaselineOn).NotNull();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
    }
}

internal sealed class CorrectBaselineHandler(IepEditWrites edits, BranchDateReads dates, TimeProvider clock) : ICommandHandler<CorrectBaselineCommand, IepItem>
{
    private const int MaxQuantity = 1_000_000;

    public async Task<Result<IepItem>> HandleAsync(CorrectBaselineCommand command, CancellationToken ct = default)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, supervisorOnly: true, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange iep, IepObjective objective) = found.Value!;
        int highest = objective.MeasurementType switch
        {
            MeasurementType.Rating => CatalogDefinitions.HighestRating,
            MeasurementType.PercentCorrect => 100,
            _ => MaxQuantity,
        };
        if (command.Baseline < 0 || command.Baseline > highest)
        {
            return IepErrors.BaselineOutOfRange;
        }

        if (command.BaselineOn > BranchDateReads.DateIn(await dates.ZoneAsync(iep.Rights.Student!.BranchId, ct), clock.GetUtcNow()))
        {
            return IepErrors.BaselineInFuture;
        }

        return await edits.SaveAsync(
            iep, IepHistoryKind.BaselineCorrected,
            (i, now) => i.Changed(objective.CorrectBaseline(command.Baseline!.Value, command.BaselineOn!.Value, command.Reason!.Trim()), now), ct);
    }
}

internal sealed class StopIepObjectiveValidator : AbstractValidator<StopIepObjectiveCommand>
{
    public StopIepObjectiveValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(Written.NoteMaxLength);
}

internal sealed class StopIepObjectiveHandler(IepEditWrites edits) : ICommandHandler<StopIepObjectiveCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(StopIepObjectiveCommand command, CancellationToken ct = default)
    {
        Result<ObjectiveToChange> found = await edits.FindObjectiveAsync(command.Id, command.ObjectiveId, command.ExpectedVersion, supervisorOnly: true, ct);
        return found.IsFailure ? found.Error
            : found.Value!.Iep.Status != IepStatus.Active ? IepErrors.StopOnActiveOnly
            : await edits.SaveAsync(
                found.Value.In, IepHistoryKind.ObjectiveStopped,
                (i, now) => i.StopObjective(found.Value.Objective, command.Reason!.Trim(), edits.UserId, now), ct);
    }
}
