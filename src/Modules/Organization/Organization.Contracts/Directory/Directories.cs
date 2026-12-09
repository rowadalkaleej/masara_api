namespace Organization.Contracts.Directory;

/// <summary>A branch as other modules see it.</summary>
public sealed record BranchSummary(Guid Id, string Code, string NameAr, string NameEn, string City, bool IsActive);

/// <summary>Read access to branches for every other module (existence, names, status).</summary>
public interface IBranchDirectory
{
    Task<BranchSummary?> GetAsync(Guid branchId, CancellationToken ct = default);

    Task<IReadOnlyList<BranchSummary>> GetManyAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>Every branch, active or not, ordered by code.</summary>
    Task<IReadOnlyList<BranchSummary>> GetAllAsync(CancellationToken ct = default);
}
