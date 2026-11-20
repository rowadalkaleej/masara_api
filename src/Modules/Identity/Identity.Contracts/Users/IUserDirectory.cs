namespace Identity.Contracts.Users;

public sealed record UserSummary(Guid Id, string FullName, string Email, bool IsActive);

/// <summary>Read access to users for other modules (branch manager, users of a branch).</summary>
public interface IUserDirectory
{
    Task<UserSummary?> GetAsync(Guid userId, CancellationToken ct = default);

    Task<IReadOnlyList<UserSummary>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);

    /// <summary>Users holding any role in the branch, ordered by name.</summary>
    Task<IReadOnlyList<UserSummary>> GetUsersInBranchAsync(Guid branchId, int page, int pageSize, CancellationToken ct = default);

    /// <summary>Whether the user holds an active role assigned in that branch (the branch manager warning).</summary>
    Task<bool> HasRoleInBranchAsync(Guid userId, Guid branchId, CancellationToken ct = default);
}
