using System.Text.Json;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Services;
using Catalog.Domain.Services;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure;

/// <summary>What refers to a definition from the module's own tables (FR-DEF-04/07), beside the children and the links to it
/// that <see cref="ModuleDefinitionUsage{TContext}"/> counts. Every reference is in one of the two: an entry that nothing
/// reports can be deleted.</summary>
internal sealed class CatalogUsageProvider(CatalogDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
    [
        new("catalog.branch_services", await db.BranchServices.CountAsync(s => s.DefinitionId == definitionId, ct)),
        new("catalog.standard_set", await db.StandardSetEntries.CountAsync(e => e.DefinitionId == definitionId, ct)),
        new("catalog.default_template", await db.DefaultTemplates.CountAsync(m => m.TemplateId == definitionId, ct)),
        new("catalog.own_text", await db.OwnTextObjectives.CountAsync(o => o.SkillItemId == definitionId || o.ObjectiveId == definitionId, ct)),
        new("catalog.used_versions", await db.ChecklistVersions.CountAsync(v => v.ChecklistId == definitionId && v.UsedAt != null, ct)),
        new("catalog.checklist.items", type is CatalogDefinitions.SkillItem or CatalogDefinitions.Objective ? await db.CountChecklistsEverWithAsync(definitionId, ct) : 0),
        new("catalog.skill.mastery", type == CatalogDefinitions.MeasurementMethod ? await CountSkillsMeasuredByAsync(definitionId, ct) : 0),
        .. await CountListingAsync(definitionId, type, ct),
    ];

    /// <summary>The mastery criteria of a skill name their method inside the JSON, with no link.</summary>
    private Task<int> CountSkillsMeasuredByAsync(Guid methodId, CancellationToken ct)
    {
        string mastery = JsonSerializer.Serialize(new { mastery = new { methodId } });
        return db.Definitions.CountAsync(d => d.Type == CatalogDefinitions.Skill && EF.Functions.JsonContains(d.Attributes, mastery), ct);
    }

    /// <summary>The entries that list this one in an inverse link set. Those links are kept with this entry, so it is their
    /// source and not their target.</summary>
    private async Task<IReadOnlyList<UsageCount>> CountListingAsync(Guid definitionId, string type, CancellationToken ct)
    {
        List<UsageCount> counts = [];
        foreach (DefinitionTypeSpec listing in CatalogDefinitions.Registry.All)
        {
            foreach (LinkSpec set in listing.Links.Where(l => l.InverseOf?.SourceType == type))
            {
                string name = set.InverseOf!.Value.Name;
                counts.Add(new($"{listing.Key}.{set.Name}", await db.DefinitionLinks.CountAsync(l => l.SourceId == definitionId && l.Name == name, ct)));
            }
        }

        return counts;
    }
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
