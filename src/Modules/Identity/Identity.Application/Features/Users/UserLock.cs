using Identity.Domain.Users;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Users;

/// <summary>Lets the sign-ins of one user, and the changes that end their sessions, run one after the other.</summary>
internal static class UserLock
{
    /// <summary>
    /// The user as last saved, locked until the command's transaction ends, or null. Whoever counts a sign-in needs it: the
    /// version of the user does not cover the attempts, the lockout and the last sign-in, which have their own table. Whoever
    /// ends every session needs it, to find the one that a sign-in is about to start. The lock is the one that the update of
    /// the row takes anyway, so it stops nothing that the update did not. Whatever the command decides on (a reset link, a
    /// session) must be read after it: the version no longer refuses what was read before it.
    /// </summary>
    public static async Task<ApplicationUser?> LockAsync(IdentityModuleDbContext db, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM identity.users WHERE \"Id\" = {id} FOR NO KEY UPDATE", ct);
        return await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
    }
}
