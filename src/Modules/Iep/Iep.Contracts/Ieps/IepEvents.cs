using BuildingBlocks.Events;

namespace Iep.Contracts.Ieps;

/// <summary>The system made a Draft IEP from an approved diagnosis. <see cref="ApprovedBy"/> approved the diagnosis.</summary>
public sealed record IepDraftCreated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid IepId, Guid StudentId, Guid ApprovedBy) : IIntegrationEvent;
