using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Application.Features.AgeRanges;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;
using Catalog.Domain;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using static Catalog.Application.Features.Entries.EntryReads;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Objectives;

internal sealed class ListSkillItemObjectivesHandler(CatalogDbContext db)
    : IQueryHandler<ListSkillItemObjectivesQuery, IReadOnlyList<SkillItemObjective>>
{
    public async Task<Result<IReadOnlyList<SkillItemObjective>>> HandleAsync(ListSkillItemObjectivesQuery query, CancellationToken ct = default)
    {
        if (!await db.Definitions.AnyAsync(d => d.Id == query.SkillItemId && d.Type == CatalogDefinitions.SkillItem, ct))
        {
            return CatalogErrors.SkillItemNotFound;
        }

        List<ReferenceDefinition> linked = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.Objective
                && db.DefinitionLinks.Any(l => l.SourceId == d.Id && l.Name == CatalogDefinitions.SkillItemLinks && l.TargetId == query.SkillItemId))
            .OrderBy(d => d.Code).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(db.Definitions, linked, ct);
        (ReferenceDefinition Row, JsonObject Attributes)[] objectives =
            [.. linked.Where(o => effective[o.Id]).Select(o => (o, DefinitionAttributes.Parse(o.Attributes)))];

        Dictionary<Guid, ReferenceDefinition> goals = await ByIdAsync(db, objectives.Select(o => o.Row.ParentId!.Value), ct);
        Dictionary<Guid, ReferenceDefinition> domains = await ByIdAsync(db, goals.Values.Select(g => g.ParentId!.Value), ct);
        Dictionary<Guid, ReferenceDefinition> strategies = await ByIdAsync(db, objectives.Select(o => IdOf(o.Attributes, A.SuggestedStrategy)).OfType<Guid>(), ct);
        Dictionary<Guid, decimal> ownTargets = await OwnTargetsAsync(query.SkillItemId, objectives, ct);
        ILookup<Guid, LinkedAgeRange> ageRanges = await AgeRangeReader.OfAsync(db, objectives.Select(o => o.Row.Id), ct);

        return Result.Success<IReadOnlyList<SkillItemObjective>>(
        [
            .. objectives.Select(o =>
            {
                ReferenceDefinition goal = goals[o.Row.ParentId!.Value];
                ReferenceDefinition? strategy = IdOf(o.Attributes, A.SuggestedStrategy) is { } id ? strategies.GetValueOrDefault(id) : null;
                return new SkillItemObjective(
                    o.Row.Id,
                    o.Row.Code,
                    new ObjectiveGoal(goal.Id, goal.Code, goal.NameAr, goal.NameEn, Name(domains[goal.ParentId!.Value]), IdOf(DefinitionAttributes.Parse(goal.Attributes), A.Subject)),
                    new LocalizedText(o.Row.NameAr, o.Row.NameEn),
                    Text(o.Attributes, A.Condition)!,
                    Text(o.Attributes, A.Criterion)!,
                    o.Attributes[A.MeasurementType]!.GetValue<string>(),
                    o.Attributes[A.Target]?.GetValue<decimal>() ?? (ownTargets.TryGetValue(o.Row.Id, out decimal own) ? own : null),
                    o.Attributes[A.MasteryRule].Deserialize<MasteryRule>(JsonSerializerOptions.Web),
                    strategy is { IsActive: true } ? Name(strategy) : null,
                    Text(o.Attributes, A.SuggestedFamilyActivity),
                    o.Row.ReviewedAt is not null,
                    [.. ageRanges[o.Row.Id]]);
            }),
        ]);
    }

    /// <summary>The default target of each objective without one: the asked skill item's, or when that is not a quantity the
    /// first linked quantity's.</summary>
    private async Task<Dictionary<Guid, decimal>> OwnTargetsAsync(
        Guid skillItem, IReadOnlyList<(ReferenceDefinition Row, JsonObject Attributes)> objectives, CancellationToken ct)
    {
        Guid[] without = [.. objectives.Where(o => o.Attributes[A.Target] is null).Select(o => o.Row.Id)];
        var links = await db.DefinitionLinks.AsNoTracking()
            .Where(l => without.Contains(l.SourceId) && l.Name == CatalogDefinitions.SkillItemLinks)
            .Select(l => new { l.SourceId, l.TargetId }).ToListAsync(ct);
        Dictionary<Guid, decimal> targets = await SkillItemTargets.ReadAsync(db, [.. links.Select(l => l.TargetId).Distinct()], ct);
        return links.Where(l => targets.ContainsKey(l.TargetId)).GroupBy(l => l.SourceId)
            .ToDictionary(g => g.Key, g => targets[g.OrderByDescending(l => l.TargetId == skillItem).ThenBy(l => l.TargetId).First().TargetId]);
    }
}

/// <summary>The targets of the skill items that are a quantity.</summary>
internal static class SkillItemTargets
{
    public static async Task<Dictionary<Guid, decimal>> ReadAsync(CatalogDbContext db, IReadOnlyCollection<Guid> skillItems, CancellationToken ct)
    {
        Guid[] ids = [.. skillItems];
        var rows = await db.Definitions.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Attributes }).ToListAsync(ct);
        return rows.Select(r => (r.Id, Target: DefinitionAttributes.Parse(r.Attributes)[A.Target]?.GetValue<decimal>()))
            .Where(r => r.Target is not null).ToDictionary(r => r.Id, r => r.Target!.Value);
    }
}
