using BuildingBlocks.Events;

namespace Organization.Contracts.Branches;

public sealed record BranchCreated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid BranchId, Guid CompanyId) : IIntegrationEvent;

/// <summary>Identity reacts: users assigned there lose that branch's permissions on their next request.</summary>
public sealed record BranchDeactivated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid BranchId, Guid CompanyId) : IIntegrationEvent;

public sealed record BranchActivated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid BranchId, Guid CompanyId) : IIntegrationEvent;
