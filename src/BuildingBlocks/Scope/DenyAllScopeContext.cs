namespace BuildingBlocks.Scope;

/// <summary>
/// The fallback <see cref="IScopeContext"/>: no branch, no permissions, no access. Registered with
/// <c>TryAdd</c> so the Identity module's real implementation replaces it; until then nothing that needs
/// a permission can be reached by accident.
/// </summary>
public sealed class DenyAllScopeContext : IScopeContext
{
    private static readonly IReadOnlySet<string> NoPermissions = new HashSet<string>();
    private static readonly IReadOnlySet<Guid> NoBranches = new HashSet<Guid>();

    public Guid CompanyId => Guid.Empty;

    public Guid? ActiveBranchId => null;

    public Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken ct = default) =>
        Task.FromResult(NoPermissions);

    public Task<bool> CanAccessBranchAsync(Guid branchId, string? permission, CancellationToken ct = default) =>
        Task.FromResult(false);

    public Task<IReadOnlySet<Guid>> GetAccessibleBranchIdsAsync(string permission, CancellationToken ct = default) =>
        Task.FromResult(NoBranches);

    public Task<bool> HoldsCompanyWideAsync(string permission, CancellationToken ct = default) => Task.FromResult(false);

    public Task<bool> IsBranchActiveAsync(Guid branchId, CancellationToken ct = default) => Task.FromResult(false);
}
