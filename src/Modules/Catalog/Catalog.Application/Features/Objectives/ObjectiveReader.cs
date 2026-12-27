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

/// <summary>An active objective with what it is linked to.</summary>
/// <param name="Objective">With its own target only: null for a quantity without one.</param>
/// <param name="Quantities">Its skill items that are a quantity.</param>
internal sealed record LinkedObjective(
    SkillItemObjective Objective, IReadOnlyList<Guid> SkillItemIds, IReadOnlyDictionary<Guid, SkillItemQuantity> Quantities)
{
    /// <summary>That of this skill item, or when it is not a quantity that of the first linked one.</summary>
    public SkillItemQuantity? QuantityOf(Guid? skillItem = null) =>
        Quantities.OrderByDescending(q => q.Key == skillItem).ThenBy(q => q.Key).Select(q => q.Value).FirstOrDefault();
}

/// <summary>The one reading of objectives by their skill items. The number of skill items does not change the number of
/// queries.</summary>
internal static class ObjectiveReader
{
    /// <summary>The active objectives linked to at least one of the skill items, by code.</summary>
    public static async Task<IReadOnlyList<LinkedObjective>> LinkedToAsync(CatalogDbContext db, IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct)
    {
        Guid[] asked = [.. skillItemIds];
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
        Dictionary<Guid, SkillItemQuantity> quantities = await SkillItemQuantities.ReadAsync(db, [.. skillItems.SelectMany(i => i).Distinct()], ct);
        return
        [
            .. objectives.Select(o => new LinkedObjective(
                Read(o.Row, o.Attributes), [.. skillItems[o.Row.Id]],
                skillItems[o.Row.Id].Where(quantities.ContainsKey).ToDictionary(i => i, i => quantities[i]))),
        ];

        SkillItemObjective Read(ReferenceDefinition row, JsonObject attributes)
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
                attributes[A.Target]?.GetValue<decimal>(),
                attributes[A.MasteryRule].Deserialize<MasteryRule>(JsonSerializerOptions.Web),
                strategy is { IsActive: true } ? Name(strategy) : null,
                Text(attributes, A.SuggestedFamilyActivity),
                row.ReviewedAt is not null,
                [.. ageRanges[row.Id]]);
        }
    }
}

/// <summary>The skill items that are a quantity.</summary>
internal static class SkillItemQuantities
{
    public static async Task<Dictionary<Guid, SkillItemQuantity>> ReadAsync(CatalogDbContext db, IReadOnlyCollection<Guid> skillItems, CancellationToken ct)
    {
        Guid[] ids = [.. skillItems];
        var rows = await db.Definitions.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Attributes }).ToListAsync(ct);
        return rows.Select(r => (r.Id, Attributes: DefinitionAttributes.Parse(r.Attributes))).Where(r => r.Attributes[A.Target] is not null)
            .ToDictionary(r => r.Id, r => new SkillItemQuantity(
                Text(r.Attributes, A.Unit)!, r.Attributes[A.Direction]!.GetValue<string>(), r.Attributes[A.Target]!.GetValue<decimal>()));
    }
}
