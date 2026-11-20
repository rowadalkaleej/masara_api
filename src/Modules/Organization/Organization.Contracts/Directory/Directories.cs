namespace Organization.Contracts.Directory;

/// <summary>A branch as other modules see it.</summary>
public sealed record BranchSummary(Guid Id, Guid CompanyId, string Code, string NameAr, string NameEn, string City, bool IsActive);

/// <summary>The company as other modules see it.</summary>
public sealed record CompanySummary(Guid Id, string Code, string NameAr, string NameEn, bool HasLogo);

/// <summary>Read access to branches for every other module (existence, company, names, status).</summary>
public interface IBranchDirectory
{
    Task<BranchSummary?> GetAsync(Guid branchId, CancellationToken ct = default);

    Task<IReadOnlyList<BranchSummary>> GetManyAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default);

    /// <summary>Every branch of the company, active or not, ordered by code.</summary>
    Task<IReadOnlyList<BranchSummary>> GetAllAsync(Guid companyId, CancellationToken ct = default);
}

/// <summary>Read access to the company.</summary>
public interface ICompanyDirectory
{
    Task<CompanySummary?> GetAsync(Guid companyId, CancellationToken ct = default);

    /// <summary>The single company of release 1, or <see langword="null"/> before it is seeded.</summary>
    Task<CompanySummary?> GetDefaultAsync(CancellationToken ct = default);
}
