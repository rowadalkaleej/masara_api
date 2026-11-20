using System.Net;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using Identity.Domain.Access;
using Identity.Domain.SecurityEvents;
using Identity.Infrastructure.Persistence;

namespace Identity.Infrastructure.SecurityEvents;

/// <summary>
/// Adds a security event for an administrative action to the handler's unit of work: the actor is the
/// caller, the address and user agent come from the request (null for jobs and seeding).
/// </summary>
internal sealed class SecurityEventWriter(
    IdentityModuleDbContext db,
    ICurrentUser currentUser,
    IAuditContextAccessor request,
    TimeProvider clock)
{
    public SecurityEvent Record(
        SecurityEventType type,
        Guid? targetUserId = null,
        ScopeType? scopeType = null,
        Guid? scopeId = null,
        object? details = null,
        string? targetEmail = null)
    {
        AuditContext context = request.GetCurrent();
        var securityEvent = SecurityEvent.Record(
            type,
            clock.GetUtcNow(),
            actorUserId: currentUser.UserId,
            targetUserId: targetUserId,
            targetEmail: targetEmail,
            sessionId: currentUser.SessionId,
            ipAddress: IPAddress.TryParse(context.IpAddress, out IPAddress? ip) ? ip : null,
            userAgent: context.UserAgent,
            details: details,
            scopeType: scopeType?.ToString(),
            scopeId: scopeId);
        db.SecurityEvents.Add(securityEvent);
        return securityEvent;
    }
}
