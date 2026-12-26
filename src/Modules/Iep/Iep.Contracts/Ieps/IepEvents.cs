using BuildingBlocks.Events;

namespace Iep.Contracts.Ieps;

/// <summary>The system made a Draft IEP from an approved diagnosis. <see cref="ApprovedBy"/> approved the diagnosis.</summary>
public sealed record IepDraftCreated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ApprovedBy) : IIntegrationEvent;

/// <summary><see cref="By"/> changed something on the IEP. Raised once for each line that an edit adds to its history, which says
/// what changed.</summary>
public sealed record IepEdited(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>A Draft IEP should be active within a few days. Raised once for each IEP.</summary>
public sealed record IepActivationNear(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId) : IIntegrationEvent;
