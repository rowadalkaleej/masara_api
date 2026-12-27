using BuildingBlocks.Events;

namespace Iep.Contracts.Ieps;

/// <summary>The system made a Draft IEP from an approved diagnosis. <see cref="ApprovedBy"/> approved the diagnosis.</summary>
public sealed record IepDraftCreated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ApprovedBy) : IIntegrationEvent;

/// <summary><see cref="By"/> changed something on the IEP. Raised once for each line that an edit adds to its history, which says
/// what changed.</summary>
public sealed record IepEdited(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>An objective in own words waits for a Supervisor's decision: <see cref="By"/> wrote it, or sent it again after a
/// rejection.</summary>
public sealed record PendingObjectiveSent(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ObjectiveId, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> rejected a Pending objective. The IEP has the reason.</summary>
public sealed record PendingObjectiveRejected(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ObjectiveId, Guid By) : IIntegrationEvent;

/// <summary><see cref="By"/> activated a Draft IEP. It is in force from <see cref="StartDate"/> to <see cref="EndDate"/>, both included.
/// <see cref="SessionServiceIds"/> are its session services that run: the IEP has the provider, the numbers and the total of each.</summary>
public sealed record IepActivated(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, DateOnly StartDate, DateOnly EndDate, IReadOnlyList<Guid> SessionServiceIds, Guid By)
    : IIntegrationEvent;

/// <summary>The guardians see something of an IEP of which they saw nothing: <see cref="By"/> confirmed it with the activation, or
/// later.</summary>
public sealed record IepShownToGuardian(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>A Draft IEP should be active within a few days. Raised once for each IEP.</summary>
public sealed record IepActivationNear(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId) : IIntegrationEvent;
