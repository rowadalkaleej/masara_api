using Identity.Contracts.Users;
using Identity.Domain.Users;
using SharedKernel.People;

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
        new(u.FullNameEn, u.Gender?.ToString(), u.EmployeeCode, u.NationalId, u.JobTitle, u.Qualification, u.HireDate, u.ToPerson());

    public static PersonFields ToPerson(this ApplicationUser u) => new(
        u.FirstNameAr, u.FatherNameAr, u.GrandfatherNameAr, u.FamilyNameAr,
        u.FirstNameEn, u.FatherNameEn, u.GrandfatherNameEn, u.FamilyNameEn,
        u.NationalityId, u.IdType?.ToString(), u.IdIssueDate, u.IdExpiryDate, u.Employer, u.EducationLevelId,
        u.AlternatePhone, u.HomePhone, u.WorkPhone, u.Address.ToFields());

    public static AddressFields ToFields(this NationalAddress a) =>
        new(a.BuildingNumber, a.Street, a.District, a.City, a.PostalCode, a.AdditionalNumber, a.ShortCode, a.UnitNumber);

    public static NationalAddress ToAddress(this AddressFields? a) => a is null
        ? NationalAddress.Empty
        : new NationalAddress(a.BuildingNumber, a.Street, a.District, a.City, a.PostalCode, a.AdditionalNumber, a.ShortCode, a.UnitNumber).Clean();

    public static PersonDetails ToDetails(this PersonFields p) => new(
        p.FirstNameAr, p.FatherNameAr, p.GrandfatherNameAr, p.FamilyNameAr,
        p.FirstNameEn, p.FatherNameEn, p.GrandfatherNameEn, p.FamilyNameEn,
        p.NationalityId, Enum.TryParse(p.IdType, ignoreCase: true, out IdDocumentType t) ? t : null,
        p.IdIssueDate, p.IdExpiryDate, p.Employer, p.EducationLevelId,
        p.AlternatePhone, p.HomePhone, p.WorkPhone, p.Address.ToAddress());

    /// <summary>Applies the shared profile fields; the gender name was validated already.</summary>
    public static void ApplyProfile(this ApplicationUser u, UserProfileFields profile)
    {
        u.SetFullNameEn(profile.FullNameEn);
        u.SetEmployment(
            Enum.TryParse(profile.Gender, ignoreCase: true, out Gender g) ? g : null,
            profile.EmployeeCode, profile.NationalId, profile.JobTitle, profile.Qualification, profile.HireDate);
        if (profile.Person is { } person)
        {
            u.SetPerson(person.ToDetails());
        }
    }
}
