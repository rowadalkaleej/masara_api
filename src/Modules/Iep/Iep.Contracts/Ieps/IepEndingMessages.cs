using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

// ---- before the end

/// <summary>Something on an Active IEP that nobody has finished.</summary>
/// <param name="Kind">Waiting for a Supervisor: <c>PendingObjective</c>, <c>SupportServiceSuggestion</c>,
/// <c>AccommodationSuggestion</c>, <c>SessionChange</c> or <c>SessionFileRemoval</c>. Else <c>ObjectiveWithoutResponsible</c>, when nobody who has access is responsible for it,
/// <c>EmptySection</c>, an optional section that the settings require and that has no entry, or <c>DraftSession</c> or <c>IncompleteSession</c>.</param>
/// <param name="Id">Of the objective, the suggestion, the change or the session; null for a section.</param>
/// <param name="Name">The performance of the objective, the name of what was suggested, or that of the service of a session; null for a section.</param>
/// <param name="Section"><c>BehaviourPlan</c>, <c>TransitionPlan</c>, <c>FamilyRole</c> or <c>Consultation</c>; null for the others.</param>
/// <param name="SessionId">Only of a session or a change of one, like <paramref name="SessionNumber"/>.</param>
public sealed record IepUnfinished(string Kind, Guid? Id, IepText? Name, string? Section, Guid? SessionId = null, int? SessionNumber = null);

/// <summary>Where an Active IEP stands around its end date, by the day it is in the branch of the student.</summary>
/// <param name="Period"><c>Notice</c>: its notice period, the end date included. <c>Grace</c>: the end date is past, and the IEP is still
/// Active.</param>
/// <param name="EndsInDays">Only in the notice period: 0 on the last day.</param>
/// <param name="CompletesOn">The day on which it is Completed by itself, right after the grace period.</param>
public sealed record IepEnding(string Period, int? EndsInDays, DateOnly CompletesOn, IReadOnlyList<IepUnfinished> Unfinished);

/// <summary>Moves the end date of an Active IEP, to a later day or an earlier one.</summary>
/// <param name="ConfirmedSessions">Asked for an earlier day only: how many sessions the Supervisor was told have a day that no longer holds then.</param>
public sealed record ChangeIepEndDateCommand(Guid Id, DateOnly? EndDate, int? ConfirmedSessions, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- the end

/// <summary>In which way an IEP ended.</summary>
/// <param name="How"><c>ByItself</c>, <c>ByHand</c>, <c>Cancelled</c> or <c>NextActivated</c>: completed because <paramref name="By"/> activated
/// the next one.</param>
/// <param name="By">Null when it ended by itself.</param>
/// <param name="Reason">Only of a cancelled one.</param>
public sealed record IepEndItem(string How, DateTimeOffset At, IepPerson? By, string? Reason);

/// <summary>Completes an Active IEP. Refused while something waits for a Supervisor.</summary>
/// <param name="EndAnyway">Its Draft and Incomplete sessions stay unfinished. Without it they refuse the end.</param>
public sealed record CompleteIepCommand(Guid Id, bool EndAnyway, uint? ExpectedVersion) : ICommand<IepCompletion>;

/// <param name="CanStartReDiagnosis">As on the IEP: the moment to ask is now.</param>
public sealed record IepCompletion(IepItem Iep, bool CanStartReDiagnosis);

/// <summary>Stops a Draft or an Active IEP. What waits for a Supervisor is rejected.</summary>
public sealed record CancelIepCommand(Guid Id, string? Reason, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Has a new Draft IEP made from the last approved diagnosis of the student, after the one it gave was cancelled or deleted.</summary>
public sealed record MakeDraftIepCommand(Guid StudentId) : ICommand<IepItem>;
