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

/// <param name="Reason">Why the target changes. Needed when it is another one on an Active IEP, in the measure that the objective has, unless the objective is
/// Pending. The guardians read it in a progress report. Otherwise it is not asked for, and one that is sent is not kept.</param>
/// <param name="AnswersFlagId">The flag for which the form was opened (<see cref="IepReviewFlag"/>): it has to be open, and the target or the mastery rule another
/// one. Null for none. With another target or rule every open flag of the objective is answered, also without this.</param>
public sealed record ChangeIepObjectiveCommand(
    Guid Id, Guid ObjectiveId, IepObjectiveValues? Objective, string? Reason, Guid? AnswersFlagId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Answers a flag with what will be tried. The flag stays open, and waits for nobody until its rule holds once more for what
/// came since. For a Supervisor and who is responsible for the objective.</summary>
public sealed record AnswerReviewFlagCommand(Guid Id, Guid ObjectiveId, Guid FlagId, string? Note, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Closes a flag, for the same people. The other flag of the objective stays.</summary>
/// <param name="Note">Why nothing has to be done. Required.</param>
public sealed record DismissReviewFlagCommand(Guid Id, Guid ObjectiveId, Guid FlagId, string? Note, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="UserId">A care team member with access.</param>
public sealed record ChangeResponsibleCommand(Guid Id, Guid ObjectiveId, Guid? UserId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="Baseline">In the measure of the objective.</param>
/// <param name="BaselineOn">The day of the score.</param>
public sealed record CorrectBaselineCommand(
    Guid Id, Guid ObjectiveId, decimal? Baseline, DateOnly? BaselineOn, string? Reason, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Final. The points can get another objective after it.</summary>
public sealed record StopIepObjectiveCommand(Guid Id, Guid ObjectiveId, string? Reason, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="Reason">Needed unless the objective is <c>RuleMet</c>. One that is sent then is kept too.</param>
public sealed record MasterIepObjectiveCommand(Guid Id, Guid ObjectiveId, string? Reason, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>A Mastered objective is in progress again. Only the sessions from then on count toward its mastery rule.</summary>
public sealed record ReopenIepObjectiveCommand(Guid Id, Guid ObjectiveId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>What the student does, in which condition, and how well. Each is in Arabic, in English or in both.</summary>
public sealed record IepObjectiveWording(IepText? Performance, IepText? Condition, IepText? Criterion);

/// <summary>Writes a goal or an objective in own words, which waits for a Supervisor.</summary>
/// <param name="PointIds">The points of the IEP it is for, none of which has an objective. Empty for one of a domain.</param>
/// <param name="DomainId">An active domain, for one without points.</param>
/// <param name="SubjectId">An active subject, only of the Academic domain and required there.</param>
public sealed record WritePendingObjectiveCommand(
    Guid Id, IepObjectiveWording? Wording, IReadOnlyList<Guid>? PointIds, Guid? DomainId, Guid? SubjectId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Only while it is Pending. One that was rejected is sent again by it.</summary>
public sealed record RewordPendingObjectiveCommand(Guid Id, Guid ObjectiveId, IepObjectiveWording? Wording, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>For this IEP. Whether it joins the catalog is a separate decision there.</summary>
public sealed record ApprovePendingObjectiveCommand(Guid Id, Guid ObjectiveId, uint? ExpectedVersion) : ICommand<IepItem>;

public sealed record RejectPendingObjectiveCommand(Guid Id, Guid ObjectiveId, string? Reason, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Takes it off a Draft. A Pending one is withdrawn by it, also on an Active IEP.</summary>
public sealed record RemoveIepObjectiveCommand(Guid Id, Guid ObjectiveId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>A rejected Pending objective that the caller wrote.</summary>
/// <param name="State">Always <c>Rejected</c>.</param>
/// <param name="RejectReason">Null when the system rejected it.</param>
/// <param name="Since">When it was rejected.</param>
/// <param name="RejectCode">In place of the reason when the system rejected it, as on <see cref="IepOwnText"/>. It is the caller's again once the
/// IEP was reopened.</param>
public sealed record MyPendingObjective(
    Guid ObjectiveId, Guid IepId, IepText Performance, IepStudent Student, string State, string? RejectReason, DateTimeOffset Since, string? RejectCode);

/// <summary>What waits for the caller: the Pending objectives they wrote that were rejected, on the open IEPs of the students they still work
/// with. The longest ago first.</summary>
public sealed record ListMyPendingObjectivesQuery : IQuery<IReadOnlyList<MyPendingObjective>>;

/// <summary>For an active domain in which the IEP has no present level.</summary>
public sealed record AddPresentLevelCommand(Guid Id, Guid? DomainId, IepText? Strengths, IepText? Needs, uint? ExpectedVersion) : ICommand<IepItem>;
