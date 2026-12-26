using Identity.Domain.Users;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Users;

/// <summary>Lets the sign-ins, password changes and deactivations of one user run one after the other.</summary>
internal static class UserLock
{
    /// <summary>
    /// The user as last saved, locked until the command's transaction ends, or null. A sign-in writes the user's row too, so
    /// without the lock the slower of two commands is refused for a stale version. The lock is the one that the update of the
    /// row takes anyway, so it stops nothing that the update did not. Whatever the command decides on (a reset link, a
    /// session) must be read after it: the version no longer refuses what was read before.
    /// </summary>
    public static async Task<ApplicationUser?> LockAsync(IdentityModuleDbContext db, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM identity.users WHERE \"Id\" = {id} FOR NO KEY UPDATE", ct);
        return await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
    }
}
