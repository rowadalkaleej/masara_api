using BuildingBlocks.Events;

namespace Identity.Contracts.Users;

public sealed record UserDeactivated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid UserId) : IIntegrationEvent;

public sealed record UserActivated(Guid EventId, DateTimeOffset OccurredAtUtc, Guid UserId) : IIntegrationEvent;
