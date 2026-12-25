using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Services;
using Catalog.Domain.Services;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure;

/// <summary>Branch service selections that refer to a definition (FR-DEF-04/07), and the checklists a skill item is on now.</summary>
internal sealed class CatalogUsageProvider(CatalogDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
    [
        new("catalog.branch_services", await db.BranchServices.CountAsync(s => s.DefinitionId == definitionId && s.Status != ServiceStatus.Discontinued, ct)),
        new("catalog.checklist.items", type == CatalogDefinitions.SkillItem ? await db.CurrentChecklistVersionsWith(definitionId).CountAsync(ct) : 0),
    ];
}

internal sealed class BranchServiceDirectory(CatalogDbContext db) : IBranchServiceDirectory
{
    public async Task<string?> GetAvailabilityAsync(Guid branchId, string kind, Guid definitionId, CancellationToken ct = default) =>
        Enum.TryParse(kind, true, out ServiceKind k)
            ? (await db.BranchServices.AsNoTracking().Where(s => s.BranchId == branchId && s.Kind == k && s.DefinitionId == definitionId)
                .Select(s => (ServiceStatus?)s.Status).FirstOrDefaultAsync(ct))?.ToString()
            : null;

    public async Task<IReadOnlyList<Guid>> GetAvailableAsync(Guid branchId, string kind, CancellationToken ct = default) =>
        Enum.TryParse(kind, true, out ServiceKind k)
            ? await db.BranchServices.AsNoTracking().Where(s => s.BranchId == branchId && s.Kind == k && s.Status == ServiceStatus.Available)
                .Select(s => s.DefinitionId).ToListAsync(ct)
            : [];
}
