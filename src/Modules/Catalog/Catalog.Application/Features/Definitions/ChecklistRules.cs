using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Definitions;

/// <summary>Checklists: the default mastery rule of the objectives, <c>{ percent, sessions, consecutive }</c>, and the
/// discipline, which stays once a diagnosis used a version: its items are of that discipline in every version.</summary>
internal sealed class ChecklistRule(CatalogDbContext db) : IDefinitionRule
{
    public string Type => CatalogDefinitions.Checklist;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        if (context.Attributes[A.MasteryRule] is not JsonObject { Count: 3 } rule || !IsPercent(rule["percent"])
            || !ObjectiveRule.IsMasteryRule(Sessions(rule)))
        {
            return DefinitionRuleResult.Field("attributes.masteryRule", "validation.invalid",
                "A mastery rule is { percent, sessions, consecutive }: a whole percent from 1 to 100, in 1 to 100 sessions, in a row or not.");
        }

        if (context.Existing is { } existing
            && DefinitionAttributes.Parse(existing.Attributes)[A.Discipline]!.GetValue<string>() != context.Attributes[A.Discipline]!.GetValue<string>()
            && await db.ChecklistVersions.AnyAsync(v => v.ChecklistId == context.Id && v.UsedAt != null, ct))
        {
            return DefinitionRuleResult.Field("attributes.discipline", "catalog.checklists.discipline_fixed",
                "A diagnosis used this checklist, so its discipline stays.");
        }

        context.Attributes[A.MasteryRule] = new JsonObject
        {
            ["percent"] = (int)rule["percent"]!.GetValue<decimal>(),
            ["sessions"] = (int)rule["sessions"]!.GetValue<decimal>(),
            ["consecutive"] = rule["consecutive"]!.GetValue<bool>(),
        };
        return DefinitionRuleResult.Ok;
    }

    /// <summary>Its versions go with it: no diagnosis used one, or the checklist would be in use. Its items stay in the
    /// catalog.</summary>
    public async Task ApplyDeleteAsync(ReferenceDefinition definition, CancellationToken ct = default) =>
        db.ChecklistVersions.RemoveRange(await db.ChecklistVersions.Where(v => v.ChecklistId == definition.Id).ToListAsync(ct));

    private static bool IsPercent(JsonNode? node) =>
        node is JsonValue percent && percent.GetValueKind() == JsonValueKind.Number
        && percent.TryGetValue(out decimal value) && value is >= 1 and <= 100 && value == decimal.Truncate(value);

    /// <summary>The part an objective has too.</summary>
    private static JsonObject Sessions(JsonObject rule) =>
        new() { ["sessions"] = rule["sessions"]?.DeepClone(), ["consecutive"] = rule["consecutive"]?.DeepClone() };
}
