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
        u.Version,
        u.ToProfile());

    public static UserProfileFields ToProfile(this ApplicationUser u) =>
        new(u.FullNameEn, u.Gender?.ToString(), u.EmployeeCode, u.NationalId, u.JobTitle, u.Qualification, u.HireDate);

    /// <summary>Applies the shared profile fields; the gender name was validated already.</summary>
    public static void ApplyProfile(this ApplicationUser u, UserProfileFields profile)
    {
        u.SetFullNameEn(profile.FullNameEn);
        u.SetEmployment(
            Enum.TryParse(profile.Gender, ignoreCase: true, out Gender g) ? g : null,
            profile.EmployeeCode, profile.NationalId, profile.JobTitle, profile.Qualification, profile.HireDate);
    }
}
