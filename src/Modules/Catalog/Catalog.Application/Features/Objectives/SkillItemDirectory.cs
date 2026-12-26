using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Application.Features.AgeRanges;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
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
        List<ReferenceDefinition> linked = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.Objective
                && db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == CatalogDefinitions.SkillItemLinks && asked.Contains(l.TargetId)))
            .OrderBy(d => d.Code).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(db.Definitions, linked, ct);
        (ReferenceDefinition Row, JsonObject Attributes)[] objectives =
            [.. linked.Where(o => effective[o.Id]).Select(o => (o, DefinitionAttributes.Parse(o.Attributes)))];

        Dictionary<Guid, ReferenceDefinition> goals = await ByIdAsync(db, objectives.Select(o => o.Row.ParentId!.Value), ct);
        Dictionary<Guid, ReferenceDefinition> domains = await ByIdAsync(db, goals.Values.Select(g => g.ParentId!.Value), ct);
        Dictionary<Guid, ReferenceDefinition> strategies = await ByIdAsync(db, objectives.Select(o => IdOf(o.Attributes, A.SuggestedStrategy)).OfType<Guid>(), ct);
        ILookup<Guid, LinkedAgeRange> ageRanges = await AgeRangeReader.OfAsync(db, objectives.Select(o => o.Row.Id), ct);

        Guid[] objectiveIds = [.. objectives.Select(o => o.Row.Id)];
        ILookup<Guid, Guid> skillItems = (await db.DefinitionLinks.AsNoTracking()
            .Where(l => objectiveIds.Contains(l.SourceId) && l.Name == CatalogDefinitions.SkillItemLinks)
            .Select(l => new { l.SourceId, l.TargetId }).ToListAsync(ct)).ToLookup(l => l.SourceId, l => l.TargetId);
        Dictionary<Guid, decimal> targets = await SkillItemTargets.ReadAsync(
            db, [.. objectives.Where(o => o.Attributes[A.Target] is null).SelectMany(o => skillItems[o.Row.Id]).Distinct()], ct);

        return asked.ToDictionary(id => id, id => (IReadOnlyList<SkillItemObjective>)
            [.. objectives.Where(o => skillItems[o.Row.Id].Contains(id)).Select(o => Read(o.Row, o.Attributes, OwnTarget(id, skillItems[o.Row.Id])))]);

        // The default target of an objective without one: the asked skill item's, or when that is not a quantity the first
        // linked quantity's.
        decimal? OwnTarget(Guid skillItem, IEnumerable<Guid> linkedItems) =>
            linkedItems.Where(targets.ContainsKey).OrderByDescending(i => i == skillItem).ThenBy(i => i).Select(i => (decimal?)targets[i]).FirstOrDefault();

        SkillItemObjective Read(ReferenceDefinition row, JsonObject attributes, decimal? ownTarget)
        {
            ReferenceDefinition goal = goals[row.ParentId!.Value];
            ReferenceDefinition? strategy = IdOf(attributes, A.SuggestedStrategy) is { } id ? strategies.GetValueOrDefault(id) : null;
            return new SkillItemObjective(
                row.Id,
                row.Code,
                new ObjectiveGoal(goal.Id, goal.Code, goal.NameAr, goal.NameEn, Name(domains[goal.ParentId!.Value]), IdOf(DefinitionAttributes.Parse(goal.Attributes), A.Subject)),
                new LocalizedText(row.NameAr, row.NameEn),
                Text(attributes, A.Condition)!,
                Text(attributes, A.Criterion)!,
                attributes[A.MeasurementType]!.GetValue<string>(),
                attributes[A.Target]?.GetValue<decimal>() ?? ownTarget,
                attributes[A.MasteryRule].Deserialize<MasteryRule>(JsonSerializerOptions.Web),
                strategy is { IsActive: true } ? Name(strategy) : null,
                Text(attributes, A.SuggestedFamilyActivity),
                row.ReviewedAt is not null,
                [.. ageRanges[row.Id]]);
        }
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
