using System.Net;
using System.Text.Json;

namespace Identity.Domain.SecurityEvents;

/// <summary>
/// One row of security activity (BR-IAM-006, BR-012). Append-only: deleted only by the
/// retention job, and updated only when a student is erased, whose guardian then leaves nothing but type and time and bare ids. <see cref="Details"/> is small JSON (a reason, a role id, a permission diff) and never
/// holds passwords, tokens or hashes.
/// </summary>
internal sealed class SecurityEvent
{
    private static readonly JsonSerializerOptions DetailsJson = new(JsonSerializerDefaults.Web);

    // EF Core.
    private SecurityEvent()
    {
    }

    public Guid Id { get; private set; }
    public SecurityEventType Type { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public Guid? TargetUserId { get; private set; }
    public string? TargetEmail { get; private set; }
    public string? ScopeType { get; private set; }
    public Guid? ScopeId { get; private set; }
    public Guid? SessionId { get; private set; }
    public IPAddress? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public string? Details { get; private set; }

    public static SecurityEvent Record(
        SecurityEventType type,
        DateTimeOffset occurredAt,
        Guid? actorUserId = null,
        Guid? targetUserId = null,
        string? targetEmail = null,
        Guid? sessionId = null,
        IPAddress? ipAddress = null,
        string? userAgent = null,
        object? details = null,
        string? scopeType = null,
        Guid? scopeId = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            Type = type,
            OccurredAt = occurredAt,
            ActorUserId = actorUserId,
            TargetUserId = targetUserId,
            TargetEmail = targetEmail,
            SessionId = sessionId,
            ScopeType = scopeType,
            ScopeId = scopeId,
            IpAddress = ipAddress,
            UserAgent = userAgent is { Length: > Sessions.UserSession.UserAgentMaxLength }
                ? userAgent[..Sessions.UserSession.UserAgentMaxLength]
                : userAgent,
            Details = details is null ? null : JsonSerializer.Serialize(details, DetailsJson),
        };
}
