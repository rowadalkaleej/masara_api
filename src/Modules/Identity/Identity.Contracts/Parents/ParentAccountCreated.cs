using BuildingBlocks.Events;

namespace Identity.Contracts.Parents;

/// <summary>A parent was invited (students plan F3): the account was created with access, or access was given to an
/// account that never set a password. The Notifications module sends the welcome on the primary channel (in-app
/// always); the set-password link itself still goes by email.</summary>
public sealed record ParentInvited(Guid EventId, DateTimeOffset OccurredAtUtc, Guid UserId) : IIntegrationEvent;
