using BuildingBlocks.Events;

namespace Iep.Contracts.Ieps;

/// <summary>There is a new Draft IEP. <see cref="ApprovedBy"/> approved the diagnosis that gave it, had it made anew, or prepared it from the
/// Active one.</summary>
public sealed record IepDraftCreated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ApprovedBy) : IIntegrationEvent;

/// <summary><see cref="By"/> changed something on the IEP. Raised once for each line that an edit adds to its history, which says
/// what changed. When the IEP ends it is raised once, whatever was rejected with it, and not at all when it ends because the next one is activated:
/// that one raises it.</summary>
/// <param name="By">Null when it ended by itself.</param>
public sealed record IepEdited(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid? By) : IIntegrationEvent;

/// <summary>An objective in own words waits for a Supervisor's decision: <see cref="By"/> wrote it, or sent it again after a
/// rejection.</summary>
public sealed record PendingObjectiveSent(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ObjectiveId, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> rejected a Pending objective. The IEP has the reason.</summary>
/// <param name="By">Null when the system did, because the IEP ended.</param>
public sealed record PendingObjectiveRejected(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ObjectiveId, Guid? By) : IIntegrationEvent;

/// <summary><see cref="By"/> proposed a change of a Complete session, which waits for a Supervisor's decision.</summary>
public sealed record SessionChangeProposed(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SessionId, Guid ChangeId, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> accepted or rejected a proposed change. The session has the reason.</summary>
/// <param name="By">Null when the system rejected it, because the IEP ended.</param>
public sealed record SessionChangeDecided(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SessionId, Guid ChangeId, Guid? By) : IIntegrationEvent;

/// <summary>A session was started and nobody saved it for twice its planned length, so it no longer counts as running. Raised once for each run.</summary>
/// <param name="RunningSince">When this run began.</param>
public sealed record SessionLeftOpen(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SessionId, DateTimeOffset RunningSince) : IIntegrationEvent;

/// <summary>A session that was left open too long was saved for later, signed or undone, or its IEP ended.</summary>
public sealed record LeftOpenSessionClosed(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid SessionId) : IIntegrationEvent;

/// <summary>An objective became Rule met, or it is no longer: by a session that <see cref="By"/> completed or changed, or by their edit of the objective. Also
/// that the rule of a Mastered objective is no longer met, or is met again. It stays Mastered.</summary>
/// <param name="IsMet">False when the rule is no longer met.</param>
/// <param name="By">Null when nothing changed and it waits again, because the IEP was reopened.</param>
public sealed record ObjectiveRuleMetChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ObjectiveId, bool IsMet, Guid? By) : IIntegrationEvent;

/// <summary>The follow-up check of a Mastered objective does not reach the target, or no longer fails to: by a session that <see cref="By"/> completed or
/// changed, or by their edit of the objective.</summary>
/// <param name="HasReached">Also true when the check was cleared, or has too few attempts now.</param>
/// <param name="By">As on <see cref="ObjectiveRuleMetChanged"/>.</param>
public sealed record FollowUpCheckChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ObjectiveId, bool HasReached, Guid? By) : IIntegrationEvent;

/// <summary>An objective needs review by one of the two rules, or that rule no longer holds.</summary>
/// <param name="IsRaised">Also true when the flag was open before and waits again: after an answer, or because the IEP was reopened. False when it
/// cleared by itself, and when it no longer waits after an answer, because the rule does not hold for what came since. An answer and a
/// dismissal are an <see cref="IepEdited"/>.</param>
public sealed record ReviewFlagChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ObjectiveId, Guid FlagId, bool IsRaised) : IIntegrationEvent;

/// <summary><see cref="By"/> reopened a Mastered objective whose responsible person, <see cref="UserId"/>, left the care team meanwhile. Not raised when that person
/// is responsible for another objective that is worked on: then it was told already that they left.</summary>
public sealed record ReopenedObjectiveToReassign(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid UserId, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> activated a Draft IEP. It is in force from <see cref="StartDate"/> to <see cref="EndDate"/>, both included.
/// <see cref="SessionServiceIds"/> are its session services that run: the IEP has the provider, the numbers and the total of each.</summary>
public sealed record IepActivated(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, DateOnly StartDate, DateOnly EndDate, IReadOnlyList<Guid> SessionServiceIds, Guid By)
    : IIntegrationEvent;

/// <summary>The guardians see something of an IEP of which they saw nothing: <see cref="By"/> confirmed it with the activation or
/// later, or showed a Cancelled one.</summary>
public sealed record IepShownToGuardian(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>Something changed in parts of an IEP that the guardians see, or <see cref="By"/> showed them these parts beside the ones they saw.
/// Raised at most once for each edit, and not for what they do not see within such a part.</summary>
/// <param name="Parts">By their names in the catalog.</param>
/// <param name="SessionId">The session that is shown again, when it is about that alone.</param>
public sealed record IepVisiblePartsChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, IReadOnlyList<string> Parts, Guid By, Guid? SessionId = null) : IIntegrationEvent;

/// <summary>A Draft IEP should be active within a few days. Raised once for each IEP.</summary>
public sealed record IepActivationNear(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId) : IIntegrationEvent;

/// <summary>An Active IEP is near <see cref="EndDate"/>, its last day. Raised once for each end date.</summary>
public sealed record IepNoticeStarted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, DateOnly EndDate) : IIntegrationEvent;

/// <summary>A term is near <see cref="TermEnd"/>, its last day, while the IEP is Active. Raised once for each IEP and term.</summary>
public sealed record IepTermEndNear(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid TermId, DateOnly TermEnd) : IIntegrationEvent;

/// <summary><see cref="By"/> moved the end date of an Active IEP to a later day. A service without an end date of its own goes along.</summary>
public sealed record IepEndDateChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, DateOnly PreviousEndDate, DateOnly EndDate, Guid By) : IIntegrationEvent;

/// <summary>An IEP ended, and is read only from now on.</summary>
/// <param name="How"><c>ByItself</c>, <c>ByHand</c> or <c>NextActivated</c>: it is Completed, the last because <paramref name="By"/> activated the
/// next one at the same moment. <c>Cancelled</c>: it is Cancelled, and may have been a Draft. Another way of being completed is another value.</param>
/// <param name="StartDate">Null for a Draft, which never was in force.</param>
/// <param name="EndedOn">The day in the branch of the student, which can be before or after the end date of the IEP.</param>
/// <param name="By">Null when it ended by itself.</param>
public sealed record IepEnded(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, string How, DateOnly? StartDate, DateOnly EndedOn, Guid? By) : IIntegrationEvent;

/// <summary><see cref="By"/> made an IEP that had ended Active again. It is in force until <see cref="EndDate"/>, its new last day. What its end
/// did to the sessions is undone by whoever keeps them.</summary>
/// <param name="EndedHow">As on <see cref="IepEnded"/>, like <paramref name="EndedOn"/>.</param>
/// <param name="SessionServiceIds">Its session services that run, as on <see cref="IepActivated"/>.</param>
public sealed record IepReopened(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, string EndedHow, DateOnly EndedOn, DateOnly StartDate, DateOnly EndDate,
    IReadOnlyList<Guid> SessionServiceIds, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> deleted a Draft IEP. Nothing of it can be read any more.</summary>
public sealed record IepDraftDeleted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid By) : IIntegrationEvent;
