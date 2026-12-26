using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

/// <summary>An objective of the catalog that can be put on the IEP.</summary>
/// <param name="Subject">Only of a goal of the Academic domain.</param>
/// <param name="Target">Its own, else that of the first quantity it is linked to; null when there is neither.</param>
/// <param name="MasteryRule">Null when it has none: it then gets that of the checklist of its point, else the default one of the
/// IEP.</param>
/// <param name="SourceDiagnoses">The medical diagnoses of the student that offer it, or the category of their educational diagnosis.
/// None: it comes from the standard set, or from a point of the IEP, only.</param>
/// <param name="AgeRanges">From the youngest. None: it is for all ages.</param>
/// <param name="PointIds">The points of the IEP that it is linked to and that can get an objective: those it may be picked for.</param>
/// <param name="ObjectiveId">The objective of the IEP that has it already. It is not picked again: a point is added to that one.</param>
public sealed record OfferedIepObjective(
    Guid Id,
    string Code,
    IepText Performance,
    IepText Condition,
    IepText Criterion,
    IepEntry Domain,
    IepEntry? Subject,
    string MeasurementType,
    decimal? Target,
    IepMasteryRule? MasteryRule,
    IepEntry? SuggestedStrategy,
    IepText? SuggestedFamilyActivity,
    IReadOnlyList<IepEntry> SourceDiagnoses,
    IReadOnlyList<IepEntry> AgeRanges,
    IReadOnlyList<Guid> PointIds,
    Guid? ObjectiveId);

/// <summary>Each objective is in one of the two lists, once: those with a source diagnosis first, then by code.</summary>
/// <param name="Objectives">Those of the Age range of the IEP and those of all ages. On an IEP without an Age range only the
/// latter.</param>
/// <param name="OtherAges">The others, for "show other ages". They can be picked too.</param>
public sealed record IepObjectiveOffer(IReadOnlyList<OfferedIepObjective> Objectives, int OtherAgesCount, IReadOnlyList<OfferedIepObjective> OtherAges);

/// <summary>For who may add an objective.</summary>
/// <param name="PointIds">Only the objectives that are linked to each of these points; empty for every one that counts for the
/// student.</param>
public sealed record GetIepObjectiveOfferQuery(Guid Id, IReadOnlyList<Guid> PointIds) : IQuery<IepObjectiveOffer>;

/// <param name="ObjectiveId">Of the catalog.</param>
/// <param name="PointIds">What it is for. Without points it stands under the goal of its domain, which is only for an objective that is
/// linked to no point of the IEP.</param>
public sealed record AddIepObjectiveCommand(Guid Id, Guid? ObjectiveId, IReadOnlyList<Guid>? PointIds, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>What a person fills in on an objective. All of it is sent, also what stays as it is.</summary>
/// <param name="MeasurementType"><c>Rating</c>, <c>Quantity</c> or <c>PercentCorrect</c>.</param>
/// <param name="Unit">Only of a quantity and in both languages, like <paramref name="Direction"/>.</param>
/// <param name="Direction"><c>HigherIsBetter</c> or <c>LowerIsBetter</c>.</param>
/// <param name="Trials">Only of a percent: how many are planned for a session. It can be left out.</param>
/// <param name="MinimumAttempts">Only of a percent: a session with fewer does not count toward mastery. 5 when it is left out.</param>
/// <param name="StrategyId">An active teaching strategy, or the one the objective has; null for none.</param>
/// <param name="Priority">1 comes first; null for none.</param>
/// <param name="PointIds">Every point it covers.</param>
public sealed record IepObjectiveValues(
    string? MeasurementType,
    IepText? Unit,
    string? Direction,
    decimal? Target,
    int? Trials,
    int? MinimumAttempts,
    IepMasteryRule? MasteryRule,
    Guid? StrategyId,
    int? Priority,
    IReadOnlyList<Guid>? PointIds);

public sealed record ChangeIepObjectiveCommand(Guid Id, Guid ObjectiveId, IepObjectiveValues? Objective, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="UserId">A care team member with access.</param>
public sealed record ChangeResponsibleCommand(Guid Id, Guid ObjectiveId, Guid? UserId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="Baseline">In the measure of the objective.</param>
/// <param name="BaselineOn">The day of the score.</param>
public sealed record CorrectBaselineCommand(
    Guid Id, Guid ObjectiveId, decimal? Baseline, DateOnly? BaselineOn, string? Reason, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Final. The points can get another objective after it.</summary>
public sealed record StopIepObjectiveCommand(Guid Id, Guid ObjectiveId, string? Reason, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>For an active domain in which the IEP has no present level.</summary>
public sealed record AddPresentLevelCommand(Guid Id, Guid? DomainId, IepText? Strengths, IepText? Needs, uint? ExpectedVersion) : ICommand<IepItem>;
