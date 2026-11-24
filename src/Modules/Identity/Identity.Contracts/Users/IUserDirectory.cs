using BuildingBlocks.Pagination;

namespace Identity.Contracts.Users;

public sealed record UserSummary(Guid Id, string FullName, string Email, bool IsActive);

public sealed record UserRoleName(Guid Id, string NameAr, string NameEn);

/// <summary>A user who holds at least one role in a branch, with those roles.</summary>
public sealed record BranchUser(Guid Id, string FullName, string Email, bool IsActive, IReadOnlyList<UserRoleName> Roles);

/// <summary>Read access to users for other modules (branch manager, users of a branch).</summary>
public interface IUserDirectory
{
    Task<UserSummary?> GetAsync(Guid userId, CancellationToken ct = default);

    Task<IReadOnlyList<UserSummary>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>Users holding any role in the branch, ordered by name, optionally matching a name or email.</summary>
    Task<PageResponse<BranchUser>> SearchUsersInBranchAsync(Guid branchId, string? search, int page, int pageSize, CancellationToken ct = default);

    /// <summary>How many active users hold an active role in each branch (branches with none are absent).</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountUsersByBranchAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>How many distinct active users hold an active role in any of the branches.</summary>
    Task<int> CountUsersInBranchesAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>Whether the user holds the active Branch Manager role in that branch (the branch manager warning).</summary>
    Task<bool> HoldsBranchManagerRoleAsync(Guid userId, Guid branchId, CancellationToken ct = default);
}
