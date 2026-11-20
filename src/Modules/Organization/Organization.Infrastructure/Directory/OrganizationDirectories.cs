using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using Organization.Domain.Branches;
using Organization.Infrastructure.Persistence;

namespace Organization.Infrastructure.Directory;

internal sealed class BranchDirectory(OrganizationDbContext db) : IBranchDirectory
{
    public Task<BranchSummary?> GetAsync(Guid branchId, CancellationToken ct = default) =>
        Project(db.Branches.Where(b => b.Id == branchId)).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<BranchSummary>> GetManyAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. branchIds.Distinct()];
        return ids.Length == 0 ? [] : await Project(db.Branches.Where(b => ids.Contains(b.Id))).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<BranchSummary>> GetAllAsync(Guid companyId, CancellationToken ct = default) =>
        await Project(db.Branches.Where(b => b.CompanyId == companyId)).ToListAsync(ct);

    private static IQueryable<BranchSummary> Project(IQueryable<Branch> branches) =>
        branches.AsNoTracking()
            .OrderBy(b => b.Code)
            .Select(b => new BranchSummary(b.Id, b.CompanyId, b.Code, b.NameAr, b.NameEn, b.City, b.IsActive));
}

internal sealed class CompanyDirectory(OrganizationDbContext db) : ICompanyDirectory
{
    public Task<CompanySummary?> GetAsync(Guid companyId, CancellationToken ct = default) =>
        db.Companies.AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new CompanySummary(c.Id, c.Code, c.NameAr, c.NameEn, c.LogoKey != null))
            .SingleOrDefaultAsync(ct);

    public Task<CompanySummary?> GetDefaultAsync(CancellationToken ct = default) =>
        db.Companies.AsNoTracking()
            .OrderBy(c => c.CreatedAt)
            .Select(c => new CompanySummary(c.Id, c.Code, c.NameAr, c.NameEn, c.LogoKey != null))
            .FirstOrDefaultAsync(ct);
}
