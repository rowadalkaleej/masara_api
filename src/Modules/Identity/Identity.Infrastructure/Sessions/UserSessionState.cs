using Identity.Contracts.Sessions;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Identity.Infrastructure.Sessions;

/// <summary>
/// <see cref="IUserSessionState"/> over one query (session joined to its user), cached for
/// <see cref="CacheDuration"/>. In-process cache: correct for the single API host of release 1; a second
/// host would need a shared cache or a shorter duration.
/// </summary>
internal sealed class UserSessionState(
    IdentityModuleDbContext db,
    SessionStateCache cache,
    TimeProvider clock) : IUserSessionState
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(5);

    public async Task<bool> IsValidAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        if (cache.TryGet(sessionId, out bool cached))
        {
            return cached;
        }

        DateTimeOffset now = clock.GetUtcNow();
        bool valid = await db.Sessions
            .AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .Join(db.Users, s => s.UserId, u => u.Id, (s, u) => new { Session = s, User = u })
            .AnyAsync(
                x => x.Session.RevokedAt == null
                    && x.Session.IdleExpiresAt > now
                    && x.Session.AbsoluteExpiresAt > now
                    && x.User.IsActive
                    && x.User.SecurityStamp == x.Session.SecurityStamp,
                ct);

        cache.Set(sessionId, valid, CacheDuration);
        return valid;
    }
}

/// <summary>The session-check cache. Every write that ends a session calls <see cref="Evict"/> so the
/// next request is checked against the database.</summary>
internal sealed class SessionStateCache(IMemoryCache cache)
{
    public bool TryGet(Guid sessionId, out bool valid) => cache.TryGetValue(Key(sessionId), out valid);

    public void Set(Guid sessionId, bool valid, TimeSpan duration) => cache.Set(Key(sessionId), valid, duration);

    public void Evict(Guid sessionId) => cache.Remove(Key(sessionId));

    private static string Key(Guid sessionId) => $"identity:session:{sessionId:N}";
}
