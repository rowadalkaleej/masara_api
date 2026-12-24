using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.Definitions;

/// <summary>
/// The rating meanings: only their texts are edited. The seeded parts cover the 0 to 10 scale without a gap or an
/// overlap, so none is added and none is moved.
/// </summary>
internal sealed class RatingMeaningRule : IDefinitionRule
{
    private static readonly DefinitionRuleResult Fixed = DefinitionRuleResult.Fail(Error.Conflict("catalog.rating_meanings.fixed",
        "The parts of the 0 to 10 scale are fixed. Only their texts can be edited."));

    public string Type => CatalogDefinitions.RatingMeaning;

    public Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default) =>
        Task.FromResult(context.Existing is { } existing && KeepsItsPart(context.Attributes, DefinitionAttributes.Parse(existing.Attributes))
            ? DefinitionRuleResult.Ok
            : Fixed);

    /// <summary>An edit may leave the numbers out: they are filled in again. Other numbers are refused.</summary>
    private static bool KeepsItsPart(JsonObject attributes, JsonObject current)
    {
        foreach (string end in new[] { "from", "to" })
        {
            long value = current[end]!.GetValue<long>();
            if (attributes[end] is { } sent && sent.GetValue<long>() != value)
            {
                return false;
            }

            attributes[end] = value;
        }

        return true;
    }
}

/// <summary>
/// Skill items: a quantity has a unit, a target and a direction, and the other types have none of them. The ages are
/// optional, in whole months, and given as both ends of the range. An item of a checklist stays in its discipline.
/// </summary>
internal sealed class SkillItemRule(CatalogDbContext db) : IDefinitionRule
{
    private static readonly string[] QuantityFields = ["unit", "target", "direction"];

    public string Type => CatalogDefinitions.SkillItem;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        List<FieldError> errors = [.. QuantityErrors(context.Attributes), .. AgeErrors(context.Attributes)];
        if (await IsOnAChecklistOfAnotherDisciplineAsync(context, ct))
        {
            errors.Add(new("attributes.discipline", "catalog.skill_items.on_checklist", "The item is on a checklist of another discipline."));
        }

        return new DefinitionRuleResult(errors);
    }

    private async Task<bool> IsOnAChecklistOfAnotherDisciplineAsync(DefinitionRuleContext context, CancellationToken ct)
    {
        string discipline = context.Attributes["discipline"]!.GetValue<string>();
        if (context.Existing is not { } existing || DefinitionAttributes.Parse(existing.Attributes)["discipline"]!.GetValue<string>() == discipline)
        {
            return false;
        }

        string same = new JsonObject { ["discipline"] = discipline }.ToJsonString();
        return await db.CurrentChecklistVersionsWith(context.Id)
            .AnyAsync(v => !db.Definitions.Any(d => d.Id == v.ChecklistId && EF.Functions.JsonContains(d.Attributes, same)), ct);
    }

    private static IEnumerable<FieldError> QuantityErrors(JsonObject attributes)
    {
        bool quantity = attributes["type"]!.GetValue<string>() == CatalogDefinitions.QuantityType;
        foreach (string field in QuantityFields.Where(f => attributes[f] is null == quantity))
        {
            yield return quantity
                ? new($"attributes.{field}", "validation.required", "A quantity needs a unit, a target and a direction.")
                : new($"attributes.{field}", "validation.not_allowed", "Only a quantity has a unit, a target and a direction.");
        }
    }

    private static IEnumerable<FieldError> AgeErrors(JsonObject attributes)
    {
        long? from = attributes["ageFromMonths"]?.GetValue<long>();
        long? to = attributes["ageToMonths"]?.GetValue<long>();
        if (from is null != to is null)
        {
            yield return new($"attributes.{(from is null ? "ageFromMonths" : "ageToMonths")}", "validation.required", "Give both ends of the ages, or neither.");
        }
        else if (from > to)
        {
            yield return new("attributes.ageToMonths", "validation.out_of_range", "The last age must not be below the first.");
        }
    }
}
