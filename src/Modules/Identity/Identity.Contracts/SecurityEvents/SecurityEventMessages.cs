using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Identity.Contracts.SecurityEvents;

/// <summary>
/// Security activity (BR-IAM-006, BR-012), newest first, <c>identity.security_events.view</c>. A caller who
/// holds it organization-wide sees everything; otherwise events in their branches and the unscoped events (sign-in,
/// password) of users assigned there. <see cref="Type"/> is the camelCase event type.
/// </summary>
public sealed record ListSecurityEventsQuery(
    string? Type, Guid? UserId, DateTimeOffset? From, DateTimeOffset? To, Guid? BranchId, int Page = 1, int PageSize = 20)
    : IQuery<PageResponse<SecurityEventItem>>;

public sealed record SecurityEventItem(
    Guid Id,
    string Type,
    DateTimeOffset OccurredAt,
    Guid? ActorUserId,
    string? ActorName,
    string? ActorNameEn,
    Guid? TargetUserId,
    string? TargetName,
    string? TargetNameEn,
    string? TargetEmail,
    string? ScopeType,
    Guid? ScopeId,
    string? IpAddress,
    string? UserAgent,
    JsonElement? Details);

/// <summary>The event types a filter accepts, camelCase.</summary>
public sealed record GetSecurityEventTypesQuery : IQuery<IReadOnlyList<string>>;
