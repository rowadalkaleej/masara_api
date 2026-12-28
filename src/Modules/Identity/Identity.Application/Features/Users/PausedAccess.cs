using Identity.Contracts.Parents;
using Identity.Domain.Users;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Users;

/// <summary>Whether somebody is kept out only because their access as a guardian is paused. Asked once they have proven who they are, by a password, a code, a link or
/// a refresh token.</summary>
internal static class PausedAccess
{
    /// <summary>Who was deactivated by an administrator stays deactivated, whatever becomes of their children.</summary>
    public static bool CanBePaused(ApplicationUser user) => user.IsActive || user.DeactivatedBySystem;

    /// <summary>Not for the staff, who hold another role: they go on as staff.</summary>
    public static async Task<bool> IsAllTheyHaveAsync(IdentityModuleDbContext db, IPausedGuardians pausedGuardians, ApplicationUser user, CancellationToken ct) =>
        CanBePaused(user) && !await db.Assignments.AnyAsync(a => a.UserId == user.Id, ct) && await pausedGuardians.IsPausedAsync(user.Id, ct);
}
