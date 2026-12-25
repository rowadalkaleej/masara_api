using BuildingBlocks.Behaviors;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Sessions;

/// <summary>Ends a user's live sessions (deactivation, password reset, admin revoke), one
/// <c>SessionRevoked</c> event each, and drops them from the session-check cache.</summary>
internal sealed class SessionRevoker(
    IdentityModuleDbContext db,
    SessionStateCache cache,
    AfterCommit afterCommit,
    SecurityEventWriter events,
    TimeProvider clock)
{
    public async Task<int> RevokeAllAsync(Guid userId, Guid? by, SessionRevokeReason reason, Guid? exceptSessionId, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        List<UserSession> live = await db.Sessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != exceptSessionId
                && s.IdleExpiresAt > now && s.AbsoluteExpiresAt > now)
            .ToListAsync(ct);
        foreach (UserSession session in live)
        {
            session.Revoke(by, reason, now);
            events.Record(SecurityEventType.SessionRevoked, userId, details: new { reason = reason.ToString(), sessionId = session.Id });
            Forget(session.Id);
        }

        return live.Count;
    }

    public async Task<bool> RevokeOneAsync(Guid userId, Guid sessionId, Guid? by, SessionRevokeReason reason, CancellationToken ct)
    {
        UserSession? session = await db.Sessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
        if (session is null)
        {
            return false;
        }

        if (!session.IsRevoked)
        {
            session.Revoke(by, reason, clock.GetUtcNow());
            events.Record(SecurityEventType.SessionRevoked, userId, details: new { reason = reason.ToString(), sessionId });
            Forget(sessionId);
        }

        return true;
    }

    /// <summary>Drops a revoked session from the cache now, and again once the revocation has committed: a request
    /// checked in between would otherwise read the still-live row and cache "valid" for a few more seconds.</summary>
    public void Forget(Guid sessionId)
    {
        cache.Evict(sessionId);
        afterCommit.Add(() => cache.Evict(sessionId));
    }
}
