namespace BuildingBlocks.Scope;

/// <summary>
/// The caller's organizational scope for the current request: the company, the active branch (from
/// <c>X-Branch-Id</c>, already validated for this user) and the permissions that apply there. Permissions
/// are resolved per request, never read from the token, so a change to a user's roles applies on their
/// next request (BR-015).
///
/// <para>The interface lives here so every module can consume it; Identity implements it. Until Identity
/// registers its implementation, <see cref="DenyAllScopeContext"/> grants nothing.</para>
/// </summary>
public interface IScopeContext
{
    /// <summary>The single company in release 1; <see cref="Guid.Empty"/> when unknown (anonymous).</summary>
    Guid CompanyId { get; }

    /// <summary>The branch the caller is working in, or <see langword="null"/> on company-level screens.</summary>
    Guid? ActiveBranchId { get; }

    /// <summary>Effective permission codes in the active scope (Platform ∪ Company ∪ active Branch).</summary>
    Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken ct = default);

    /// <summary>Whether the caller may act in <paramref name="branchId"/>; with a permission, whether they
    /// hold it <b>in that branch</b> (not merely in the active one).</summary>
    Task<bool> CanAccessBranchAsync(Guid branchId, string? permission, CancellationToken ct = default);

    /// <summary>Every branch in which the caller holds <paramref name="permission"/>, for filtering lists.</summary>
    Task<IReadOnlySet<Guid>> GetAccessibleBranchIdsAsync(string permission, CancellationToken ct = default);

    /// <summary>Whether the caller holds <paramref name="permission"/> without needing a branch (a platform or
    /// company role), for company-wide screens such as the Organization overview.</summary>
    Task<bool> HoldsCompanyWideAsync(string permission, CancellationToken ct = default);

    /// <summary>Whether <paramref name="branchId"/> is an active branch of the caller's company (BR-008). Unknown
    /// branches are not active.</summary>
    Task<bool> IsBranchActiveAsync(Guid branchId, CancellationToken ct = default);
}
