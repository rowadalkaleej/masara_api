using BuildingBlocks.Events;

namespace Students.Contracts;

// Outbox events (students plan, backend.md "Contracts, events"). Each one notifies the child's guardians with
// access once the Notifications module is built (ST6).

public sealed record StudentRegistered(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid BranchId) : IIntegrationEvent;

/// <summary>Personal data, photo, status or previous schools changed; <see cref="What"/> names the part.</summary>
public sealed record StudentFileChanged(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, string What) : IIntegrationEvent;
