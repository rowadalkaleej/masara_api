using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Identity.Contracts.Access;
using Identity.Contracts.Audit;

namespace Identity.Contracts.Users;

/// <summary>Users list (BR-IAM-001): search by name or email, filter by status, role and branch; scope-filtered.</summary>
public sealed record ListUsersQuery(
    string? Search, bool? IsActive, Guid? RoleId, Guid? BranchId, int Page = 1, int PageSize = 20, string? Sort = null)
    : IQuery<PageResponse<UserListItem>>;

/// <summary>The names of users by their ids, for a page that holds bare ids: of those the caller finds in the users list. Of an id that no such user
/// has, the answer says nothing, unless that account was erased.</summary>
public sealed record NameUsersQuery(IReadOnlyList<Guid> Ids) : IQuery<UserNames>;

/// <param name="Gone">Those that were the id of an account which was erased. An account that the caller may not see and an id that never was
/// one are in neither list.</param>
public sealed record UserNames(IReadOnlyList<UserName> Names, IReadOnlyList<Guid> Gone);

public sealed record UserName(Guid Id, string FullName, string? FullNameEn);

/// <summary>Fields every person shares, whatever their role (teachers plan T1). <see cref="Gender"/> is
/// <c>Male</c> or <c>Female</c>; <see cref="EmployeeCode"/> is upper-cased and unique in the organization.
/// <see cref="NationalId"/> is never written to audit rows.</summary>
public sealed record UserProfileFields(
    string? FullNameEn = null,
    string? Gender = null,
    string? EmployeeCode = null,
    string? NationalId = null,
    string? JobTitle = null,
    string? Qualification = null,
    DateOnly? HireDate = null,
    PersonFields? Person = null);

/// <summary>The Saudi national address (students plan S8); every part optional.</summary>
public sealed record AddressFields(
    string? BuildingNumber = null,
    string? Street = null,
    string? District = null,
    string? City = null,
    string? PostalCode = null,
    string? AdditionalNumber = null,
    string? ShortCode = null,
    string? UnitNumber = null);

/// <summary>Person fields every user may carry (students plan S2, added for parents): four-part names (when the
/// first name is given, the display name is built from the parts), nationality and education level (ids from the
/// Students lists), ID type (<c>NationalId</c>, <c>Iqama</c>, <c>Passport</c>, <c>Other</c>; the number is
/// <see cref="UserProfileFields.NationalId"/>), ID dates, employer, extra phones and the national address. Null
/// leaves them unchanged.</summary>
public sealed record PersonFields(
    string? FirstNameAr = null,
    string? FatherNameAr = null,
    string? GrandfatherNameAr = null,
    string? FamilyNameAr = null,
    string? FirstNameEn = null,
    string? FatherNameEn = null,
    string? GrandfatherNameEn = null,
    string? FamilyNameEn = null,
    Guid? NationalityId = null,
    string? IdType = null,
    DateOnly? IdIssueDate = null,
    DateOnly? IdExpiryDate = null,
    string? Employer = null,
    Guid? EducationLevelId = null,
    string? AlternatePhone = null,
    string? HomePhone = null,
    string? WorkPhone = null,
    AddressFields? Address = null);

public sealed record UserListItem(
    Guid Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    bool IsActive,
    bool InvitationPending,
    DateTimeOffset? LastSignInAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<RoleName> Roles,
    string? FullNameEn = null,
    string? EmployeeCode = null,
    string? JobTitle = null);

public sealed record GetUserQuery(Guid UserId) : IQuery<UserDetails>;

public sealed record UserDetails(
    Guid Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    string? PreferredLanguage,
    bool IsActive,
    bool EmailConfirmed,
    bool InvitationPending,
    bool MustChangePassword,
    bool IsLockedOut,
    bool HasProfileImage,
    DateTimeOffset? LastSignInAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeactivatedAt,
    uint Version,
    UserProfileFields Profile);

public sealed record InitialAssignment(Guid RoleId, Guid? BranchId);

/// <summary>Create a user (BR-IAM-001). With <see cref="SendInvitation"/> an email carries a set-password link
/// (72 h); otherwise a temporary password is returned once and must be changed at first sign-in (decision D3).
/// A caller who does not administer the whole organization must give at least one assignment in their own scope.</summary>
public sealed record CreateUserCommand(
    string FullName,
    string Email,
    string? PhoneNumber,
    string? PreferredLanguage,
    IReadOnlyList<InitialAssignment> Assignments,
    bool SendInvitation = true,
    UserProfileFields? Profile = null) : ICommand<CreatedUser>;

/// <summary><see cref="TemporaryPassword"/> is set only when no invitation was sent; it is shown to the
/// administrator once and never stored in clear.</summary>
public sealed record CreatedUser(UserDetails User, string? TemporaryPassword)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("User = ").Append(User.Id).Append(", TemporaryPassword = ***");
        return true;
    }
}

/// <summary><see cref="Profile"/> null leaves the shared profile fields as they are.</summary>
public sealed record UpdateUserCommand(
    Guid UserId, string FullName, string Email, string? PhoneNumber, string? PreferredLanguage, uint? ExpectedVersion,
    UserProfileFields? Profile = null)
    : ICommand<UserDetails>;

public sealed record ActivateUserCommand(Guid UserId) : ICommand;

/// <summary>Deactivate (BR-007): every session ends at once; the user stays listed and in history.</summary>
public sealed record DeactivateUserCommand(Guid UserId) : ICommand;

/// <summary>Send a new invitation link (the previous one stops working).</summary>
public sealed record ResendInvitationCommand(Guid UserId) : ICommand;

public sealed record ListUserSessionsQuery(Guid UserId) : IQuery<IReadOnlyList<SessionItem>>;

public sealed record SessionItem(
    Guid Id,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset ExpiresAt,
    string? IpAddress,
    string? UserAgent,
    bool IsCurrent);

public sealed record RevokeUserSessionCommand(Guid UserId, Guid SessionId) : ICommand;

/// <summary>End every session of the user and rotate their security stamp.</summary>
public sealed record RevokeUserAccessCommand(Guid UserId) : ICommand;

public sealed record GetUserHistoryQuery(Guid UserId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<AuditEntry>>;

/// <summary>An administrator resets a user's password (<c>identity.users.reset_password</c>): every session
/// ends; either a reset link is emailed or a temporary password is returned once.</summary>
public sealed record ResetUserPasswordCommand(Guid UserId, bool SendLink = true) : ICommand<AdminPasswordReset>;

public sealed record AdminPasswordReset(string? TemporaryPassword)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("TemporaryPassword = ").Append(TemporaryPassword is null ? "null" : "***");
        return true;
    }
}
