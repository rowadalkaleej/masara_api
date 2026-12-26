using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static Catalog.Application.Features.Entries.EntryReads;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Objectives;

/// <summary>The number of skill items does not change the number of queries.</summary>
internal sealed class SkillItemDirectory(CatalogDbContext db) : ISkillItemDirectory
{
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<SkillItemObjective>>> GetObjectivesAsync(
        IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct = default)
    {
        Guid[] asked = await SkillItems(skillItemIds).Select(d => d.Id).ToArrayAsync(ct);
        IReadOnlyList<LinkedObjective> objectives = await ObjectiveReader.LinkedToAsync(db, asked, ct);

        // The default target of an objective without one: the asked skill item's, or when that is not a quantity the first
        // linked quantity's.
        return asked.ToDictionary(id => id, id => (IReadOnlyList<SkillItemObjective>)
            [.. objectives.Where(o => o.SkillItemIds.Contains(id)).Select(o => o.Objective with { Target = o.Objective.Target ?? o.QuantityOf(id)?.Target })]);
    }

    public async Task<IReadOnlyDictionary<Guid, SkillItemPlace>> GetPlacesAsync(IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct = default)
    {
        var items = await SkillItems(skillItemIds).Select(d => new { d.Id, AreaId = d.ParentId!.Value }).ToListAsync(ct);
        Dictionary<Guid, ReferenceDefinition> areas = await ByIdAsync(db, items.Select(i => i.AreaId), ct);
        Dictionary<Guid, ReferenceDefinition> domains = await ByIdAsync(db, areas.Values.Select(a => a.ParentId!.Value), ct);

        Guid?[] domainIds = [.. domains.Keys];
        List<string> goals = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.Goal && d.Status == DefinitionStatus.Active && domainIds.Contains(d.ParentId))
            .Select(d => d.Attributes).ToListAsync(ct);
        ILookup<Guid, Guid> subjects = goals.Select(DefinitionAttributes.Parse)
            .Select(g => (Area: IdOf(g, A.SkillArea), Subject: IdOf(g, A.Subject))).Where(g => g.Area is not null && g.Subject is not null)
            .Distinct().ToLookup(g => g.Area!.Value, g => g.Subject!.Value);
        return items.ToDictionary(i => i.Id, i => new SkillItemPlace(Name(domains[areas[i.AreaId].ParentId!.Value]), [.. subjects[i.AreaId].Order()]));
    }

    private IQueryable<ReferenceDefinition> SkillItems(IReadOnlyCollection<Guid> ids)
    {
        Guid[] wanted = [.. ids.Distinct()];
        return db.Definitions.AsNoTracking().Where(d => wanted.Contains(d.Id) && d.Type == CatalogDefinitions.SkillItem);
    }
}
