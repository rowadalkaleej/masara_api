using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Identity.Contracts.Access;
using Identity.Contracts.Audit;

namespace Identity.Contracts.Users;

/// <summary>Users list (BR-IAM-001): search by name or email, filter by status, role and branch; scope-filtered.</summary>
public sealed record ListUsersQuery(
    string? Search, bool? IsActive, Guid? RoleId, Guid? BranchId, int Page = 1, int PageSize = 20, string? Sort = null)
    : IQuery<PageResponse<UserListItem>>;

public sealed record UserListItem(
    Guid Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    bool IsActive,
    bool InvitationPending,
    DateTimeOffset? LastSignInAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<RoleName> Roles);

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
    uint Version);

public sealed record InitialAssignment(Guid RoleId, Guid? BranchId);

/// <summary>Create a user (BR-IAM-001). With <see cref="SendInvitation"/> an email carries a set-password link
/// (72 h); otherwise a temporary password is returned once and must be changed at first sign-in (decision D3).
/// A caller who does not administer the whole company must give at least one assignment in their own scope.</summary>
public sealed record CreateUserCommand(
    string FullName,
    string Email,
    string? PhoneNumber,
    string? PreferredLanguage,
    IReadOnlyList<InitialAssignment> Assignments,
    bool SendInvitation = true) : ICommand<CreatedUser>;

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

public sealed record UpdateUserCommand(Guid UserId, string FullName, string Email, string? PhoneNumber, string? PreferredLanguage, uint? ExpectedVersion)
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
