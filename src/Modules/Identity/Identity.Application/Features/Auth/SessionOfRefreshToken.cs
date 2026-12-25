using Identity.Domain.Sessions;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Auth;

/// <summary>Finds the session a refresh token belongs to, for the refresh and for signing out.</summary>
internal static class SessionOfRefreshToken
{
    /// <summary>
    /// The session whose current token, or the one just rotated out, has <paramref name="hash"/>. Row locks
    /// (FOR UPDATE, inside the command's transaction): two requests racing with the same token queue here instead
    /// of both working from the same state. After two refreshes at once the last write would win otherwise, and the
    /// other caller's new token would match nothing. The second one then finds the token rotated out by the first.
    /// </summary>
    public static async Task<UserSession?> LockAsync(IdentityModuleDbContext db, byte[] hash, CancellationToken ct) =>
        await db.Sessions
            .FromSql($"SELECT * FROM identity.user_sessions WHERE \"RefreshTokenHash\" = {hash} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
        ?? await db.Sessions
            .FromSql($"SELECT * FROM identity.user_sessions WHERE \"PreviousTokenHash\" = {hash} LIMIT 1 FOR UPDATE")
            .FirstOrDefaultAsync(ct);
}
