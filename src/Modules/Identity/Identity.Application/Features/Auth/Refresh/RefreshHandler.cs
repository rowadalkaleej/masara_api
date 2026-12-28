using BuildingBlocks.Messaging;
using Identity.Application.Features.Users;
using Identity.Contracts.Auth;
using Identity.Contracts.Parents;
using Identity.Domain;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Sessions;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Auth.Refresh;

/// <summary>
/// Rotates the refresh token and issues a new access token. A token that was already rotated out means it
/// was copied: the whole sign-in is revoked (<c>RefreshReused</c>). The one exception is a short leeway
/// right after a rotation, so two requests racing from the same browser do not sign the user out.
/// </summary>
internal sealed class RefreshHandler(
    IdentityModuleDbContext db,
    Identity.Infrastructure.Auth.OrganizationSettings settings,
    AccessTokenIssuer tokens,
    SessionStateCache sessionCache,
    IPausedGuardians pausedGuardians,
    ClosedGuardianPortal closedPortal,
    TimeProvider clock) : ICommandHandler<RefreshCommand, IssuedSession>
{
    public static readonly TimeSpan ReuseLeeway = TimeSpan.FromSeconds(30);

    public async Task<Result<IssuedSession>> HandleAsync(RefreshCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.RefreshToken))
        {
            return IdentityErrors.SessionExpired;
        }

        DateTimeOffset now = clock.GetUtcNow();
        byte[] hash = RefreshTokens.Hash(command.RefreshToken);

        UserSession? session = await SessionOfRefreshToken.LockAsync(db, hash, ct);
        if (session is null)
        {
            return IdentityErrors.SessionExpired;
        }

        bool rotatedOut = !session.RefreshTokenHash.AsSpan().SequenceEqual(hash);
        if (rotatedOut && (session.IsRevoked || now - session.LastSeenAt > ReuseLeeway))
        {
            await RevokeFamilyAsync(session, command.Client, now, ct);
            return IdentityErrors.RefreshReused;
        }

        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.Id == session.UserId, ct);
        if (!session.IsActiveAt(now) || user is null || user.SecurityStamp != session.SecurityStamp)
        {
            return IdentityErrors.SessionExpired;
        }

        if (await PausedAccess.IsAllTheyHaveAsync(db, pausedGuardians, user, ct))
        {
            return IdentityErrors.GuardianAccessPaused;
        }

        if (!user.IsActive)
        {
            return IdentityErrors.SessionExpired;
        }

        // The session stays as it is, for when the portal opens again.
        if (await closedPortal.RefusesAsync(user.Id, withPhone: false, ct))
        {
            return IdentityErrors.GuardianPortalClosed;
        }

        SessionPolicy policy = await SessionPolicy.ReadAsync(settings, ct);
        (string refreshToken, byte[] refreshHash) = RefreshTokens.Create();
        session.Rotate(refreshHash, now, policy.IdleTimeout, command.IdleFor);
        await db.SaveChangesAsync(ct);
        if (!session.IsActiveAt(now))
        {
            // The idle timeout was made shorter meanwhile.
            sessionCache.Evict(session.Id);
            return IdentityErrors.SessionExpired;
        }

        return SessionIssuer.Issue(tokens, user, session, refreshToken, policy, now);
    }

    private async Task RevokeFamilyAsync(UserSession reused, ClientInfo client, DateTimeOffset now, CancellationToken ct)
    {
        List<UserSession> family = await db.Sessions
            .Where(s => s.FamilyId == reused.FamilyId && s.RevokedAt == null)
            .ToListAsync(ct);
        foreach (UserSession session in family)
        {
            session.Revoke(by: null, SessionRevokeReason.RefreshReused, now);
            db.SecurityEvents.Add(SecurityEvent.Record(
                SecurityEventType.SessionRevoked,
                now,
                targetUserId: session.UserId,
                sessionId: session.Id,
                ipAddress: SessionIssuer.ParseIp(client.IpAddress),
                userAgent: client.UserAgent,
                details: new { reason = "refresh_reused" }));
        }

        await db.SaveChangesAsync(ct);
        foreach (UserSession session in family)
        {
            sessionCache.Evict(session.Id);
        }
    }
}
