using Identity.Contracts.Users;
using SharedKernel;

namespace Identity.Contracts.Parents;

/// <summary>A parent's account fields (students plan S2, F2): email and phone are both required; the phone is the
/// sign-in name. <see cref="NationalId"/> is the ID or iqama number (unique), <see cref="Occupation"/> is stored as
/// the job title.</summary>
public sealed record ParentAccountInput(
    string? Email,
    string? Phone,
    string? PreferredLanguage,
    string? Gender,
    string? NationalId,
    string? Occupation,
    PersonFields? Person);

/// <summary>A parent account as the Students module sees it. <see cref="IsStaff"/>: the user also holds a staff role,
/// or their appointment as Supervisor waits. It says who changes the account, and not what the user may do. Then the ID number,
/// occupation, gender and personal fields are left out and the account cannot be changed here
/// (review fix C1).</summary>
public sealed record ParentAccount(
    Guid Id,
    string FullName,
    string? FullNameEn,
    string Email,
    string? Phone,
    bool IsActive,
    bool HasParentRole,
    bool InvitationPending,
    string? Gender,
    string? NationalId,
    string? Occupation,
    PersonFields Person,
    uint Version,
    string? PreferredLanguage = null,
    bool IsStaff = false);

/// <summary>
/// Parent accounts for the Students module (students plan ST2/ST4). A parent is an ordinary user; the Parent role
/// (system key <c>parent</c>, organization level) is system-managed: only this service gives or removes it, never the
/// roles screen. Writes skip the staff delegation rules on purpose: registering a student's guardian is what
/// <c>students.parents.manage</c> allows, and the Parent role grants nothing beyond the parent's own children.
/// </summary>
public interface IParentAccounts
{
    /// <summary>The user with this ID number, or this phone (any form), or this email, checked in that order.</summary>
    Task<ParentAccount?> FindAsync(string? nationalId, string? phone, string? email, CancellationToken ct = default);

    Task<IReadOnlyList<ParentAccount>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>Users among <paramref name="userIds"/> matching a name, phone, email or ID number.</summary>
    Task<IReadOnlyList<Guid>> SearchAsync(IEnumerable<Guid> userIds, string search, CancellationToken ct = default);

    /// <summary>One page of the users among <paramref name="userIds"/>, optionally matching <paramref name="search"/>
    /// as <see cref="SearchAsync"/> does, ordered by name; filtered, counted and paged in the database (review fix).</summary>
    /// <param name="sort"><c>nameEn</c> for the order by the English name.</param>
    Task<(IReadOnlyList<ParentAccount> Items, int Total)> PageAsync(
        IEnumerable<Guid> userIds, string? search, int skip, int take, string? sort = null, CancellationToken ct = default);

    /// <summary>Creates the user. With <paramref name="grantAccess"/> the Parent role is given and the invitation is
    /// sent at once (F3).</summary>
    Task<Result<ParentAccount>> CreateAsync(ParentAccountInput input, bool grantAccess, CancellationToken ct = default);

    /// <summary>Changes a parent account's fields. Refused (<c>identity.parents.staff_account</c>) for an account that
    /// <see cref="ParentAccount.IsStaff"/> (review fix C1).</summary>
    Task<Result<ParentAccount>> UpdateAsync(Guid userId, ParentAccountInput input, uint? expectedVersion, CancellationToken ct = default);

    /// <summary>Gives the Parent role (and sends the invitation if the parent never set a password), or removes it;
    /// a user left with no role at all, and no appointment that waits, is deactivated (students plan R1).</summary>
    Task<Result> SetAccessAsync(Guid userId, bool hasAccess, CancellationToken ct = default);

    /// <summary>Who among <paramref name="userIds"/> keeps their account when the data of their own child is erased (masara_docs, ADR 1): who holds a role
    /// other than Parent or ever held one, because their work for other students names them, and whose appointment as Supervisor waits.</summary>
    Task<IReadOnlySet<Guid>> WhoKeepTheirAccountAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>Deletes the account with all that is its own (masara_docs, ADR 1). The security events stay, without e-mail, address, browser and details,
    /// and so do the entries of the audit log about their appointments, without values and link. That the id was an account is kept, and when it was erased.
    /// The caller knows that no other child is left; never for one of <see cref="WhoKeepTheirAccountAsync"/>.</summary>
    /// <param name="at">When: after a restored backup that of the first erasure.</param>
    /// <returns>The key of the profile image, for the caller to delete.</returns>
    Task<string?> EraseAsync(Guid userId, DateTimeOffset at, CancellationToken ct = default);
}

public static class ParentRole
{
    public const string SystemKey = "parent";
}
