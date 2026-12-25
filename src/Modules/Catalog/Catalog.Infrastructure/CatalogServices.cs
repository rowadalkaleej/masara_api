using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Services;
using Catalog.Domain.Services;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure;

/// <summary>What refers to a definition from the module's own tables (FR-DEF-04/07). Every reference is here: an entry that
/// nothing reports can be deleted.</summary>
internal sealed class CatalogUsageProvider(CatalogDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
    [
        new("catalog.branch_services", await db.BranchServices.CountAsync(s => s.DefinitionId == definitionId && s.Status != ServiceStatus.Discontinued, ct)),
        new("catalog.standard_set", await db.StandardSetEntries.CountAsync(e => e.DefinitionId == definitionId, ct)),
        new("catalog.default_template", await db.DefaultTemplates.CountAsync(m => m.TemplateId == definitionId, ct)),
        new("catalog.own_text", await db.OwnTextObjectives.CountAsync(o => o.SkillItemId == definitionId || o.ObjectiveId == definitionId, ct)),
        new("catalog.used_versions", await db.ChecklistVersions.CountAsync(v => v.ChecklistId == definitionId && v.UsedAt != null, ct)),
        new("catalog.checklist.items", type is CatalogDefinitions.SkillItem or CatalogDefinitions.Objective ? await db.CountChecklistsEverWithAsync(definitionId, ct) : 0),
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
