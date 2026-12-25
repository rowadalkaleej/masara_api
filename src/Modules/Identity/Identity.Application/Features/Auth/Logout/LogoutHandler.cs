using BuildingBlocks;
using BuildingBlocks.Messaging;
using Identity.Contracts.Auth;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Sessions;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Auth.Logout;

/// <summary>
/// Ends the session of the access token and that of the refresh cookie. They are the same one, unless somebody signed
/// in again in another tab of the browser: that tab loses the cookie too. The cookie alone is enough, so an access token
/// that expired does not keep a session alive. Signing out of an already-ended session still succeeds.
/// </summary>
internal sealed class LogoutHandler(
    IdentityModuleDbContext db,
    ICurrentUser currentUser,
    SessionStateCache sessionCache,
    TimeProvider clock) : ICommandHandler<LogoutCommand>
{
    public async Task<Result> HandleAsync(LogoutCommand command, CancellationToken ct = default)
    {
        UserSession? ofCookie = string.IsNullOrWhiteSpace(command.RefreshToken)
            ? null
            : await SessionOfRefreshToken.LockAsync(db, RefreshTokens.Hash(command.RefreshToken), ct);
        UserSession? ofAccessToken = currentUser.UserId is { } userId && currentUser.SessionId is { } sessionId
            ? await db.Sessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct)
            : null;

        DateTimeOffset now = clock.GetUtcNow();
        List<UserSession> ended = [];
        foreach (UserSession? session in new[] { ofCookie, ofAccessToken })
        {
            if (session is null || session.IsRevoked)
            {
                continue;
            }

            session.Revoke(session.UserId, SessionRevokeReason.SignOut, now);
            db.SecurityEvents.Add(SecurityEvent.Record(
                SecurityEventType.LoggedOut,
                now,
                actorUserId: session.UserId,
                targetUserId: session.UserId,
                sessionId: session.Id,
                ipAddress: SessionIssuer.ParseIp(command.Client.IpAddress),
                userAgent: command.Client.UserAgent));
            ended.Add(session);
        }

        await db.SaveChangesAsync(ct);
        foreach (UserSession session in ended)
        {
            sessionCache.Evict(session.Id);
        }

        return Result.Success();
    }
}
