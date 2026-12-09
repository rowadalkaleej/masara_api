using BuildingBlocks.Messaging;
using Identity.Contracts.Auth;
using Identity.Domain;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Domain.Users;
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

        // Row locks (FOR UPDATE, inside the command's transaction): two refreshes racing with the same token
        // queue here instead of both rotating from the same state, where the last write would win and the
        // other caller's new token would match nothing. The second one then finds the token rotated out by
        // the first and takes the leeway path below.
        UserSession? session = await db.Sessions
            .FromSql($"SELECT * FROM identity.user_sessions WHERE \"RefreshTokenHash\" = {hash} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (session is null)
        {
            UserSession? rotatedOut = await db.Sessions
                .FromSql($"SELECT * FROM identity.user_sessions WHERE \"PreviousTokenHash\" = {hash} LIMIT 1 FOR UPDATE")
                .FirstOrDefaultAsync(ct);
            if (rotatedOut is null)
            {
                return IdentityErrors.SessionExpired;
            }

            if (rotatedOut.IsRevoked || now - rotatedOut.LastSeenAt > ReuseLeeway)
            {
                await RevokeFamilyAsync(rotatedOut, command.Client, now, ct);
                return IdentityErrors.RefreshReused;
            }

            session = rotatedOut;
        }

        ApplicationUser? user = await db.Users.SingleOrDefaultAsync(u => u.Id == session.UserId, ct);
        if (!session.IsActiveAt(now) || user is null || !user.IsActive || user.SecurityStamp != session.SecurityStamp)
        {
            return IdentityErrors.SessionExpired;
        }

        SessionPolicy policy = await SessionPolicy.ReadAsync(settings, ct);
        (string refreshToken, byte[] refreshHash) = RefreshTokens.Create();
        session.Rotate(refreshHash, now, policy.IdleTimeout);
        await db.SaveChangesAsync(ct);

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
