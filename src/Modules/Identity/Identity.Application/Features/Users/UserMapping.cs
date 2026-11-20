using Identity.Contracts.Users;
using Identity.Domain.Users;

namespace Identity.Application.Features.Users;

internal static class UserMapping
{
    public static UserDetails ToDetails(this ApplicationUser u, DateTimeOffset now) => new(
        u.Id,
        u.FullName,
        u.Email ?? string.Empty,
        u.PhoneNumber,
        u.PreferredLanguage,
        u.IsActive,
        u.EmailConfirmed,
        InvitationPending: u.PasswordHash == null,
        u.MustChangePassword,
        u.IsLockedOutAt(now),
        u.ProfileImageKey != null,
        u.LastSignInAt,
        u.CreatedAt,
        u.DeactivatedAt,
        u.Version);
}
