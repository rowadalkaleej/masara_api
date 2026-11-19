using BuildingBlocks;
using BuildingBlocks.Messaging;
using Identity.Contracts.Auth;
using Identity.Domain.SecurityEvents;
using Identity.Domain.Sessions;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Sessions;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Identity.Application.Features.Auth.Logout;

/// <summary>Ends the caller's current session. Signing out of an already-ended session still succeeds.</summary>
internal sealed class LogoutHandler(
    IdentityModuleDbContext db,
    ICurrentUser currentUser,
    SessionStateCache sessionCache,
    TimeProvider clock) : ICommandHandler<LogoutCommand>
{
    public async Task<Result> HandleAsync(LogoutCommand command, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId || currentUser.SessionId is not { } sessionId)
        {
            return Result.Success();
        }

        UserSession? session = await db.Sessions.SingleOrDefaultAsync(
            s => s.Id == sessionId && s.UserId == userId, ct);
        if (session is null || session.IsRevoked)
        {
            return Result.Success();
        }

        DateTimeOffset now = clock.GetUtcNow();
        session.Revoke(userId, SessionRevokeReason.SignOut, now);
        db.SecurityEvents.Add(SecurityEvent.Record(
            SecurityEventType.LoggedOut,
            now,
            actorUserId: userId,
            targetUserId: userId,
            sessionId: sessionId,
            ipAddress: Features.Auth.SessionIssuer.ParseIp(command.Client.IpAddress),
            userAgent: command.Client.UserAgent));
        await db.SaveChangesAsync(ct);
        sessionCache.Evict(sessionId);
        return Result.Success();
    }
}
