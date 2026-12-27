using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Application.Features.Objectives;
using Catalog.Contracts;
using Catalog.Infrastructure.Persistence;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Definitions;

/// <summary>Goals: one in the Academic domain names a subject, and one in another domain has none. One that
/// comes from a checklist names a skill area of its domain.</summary>
internal sealed class GoalRule : IDefinitionRule
{
    public string Type => CatalogDefinitions.Goal;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        bool academic = await context.Directory.GetAsync(context.ParentId!.Value, ct) is { Code: CatalogDefinitions.AcademicDomainCode };
        bool hasSubject = context.Attributes[A.Subject] is not null;
        if (context.Attributes[A.SkillArea]?.GetValue<string>() is { } area
            && (await context.Directory.GetAsync(Guid.Parse(area), ct))?.ParentId != context.ParentId)
        {
            return DefinitionRuleResult.Field("attributes.skillArea", "validation.invalid", "The skill area is not in the goal's domain.");
        }

        return (academic, hasSubject) switch
        {
            (true, false) => DefinitionRuleResult.Field("attributes.subject", "validation.required", "A goal in the Academic domain names a subject."),
            (false, true) => DefinitionRuleResult.Field("attributes.subject", "validation.not_allowed", "Only a goal in the Academic domain names a subject."),
            _ => DefinitionRuleResult.Ok,
        };
    }
}

/// <summary>
/// Objectives: worded in Arabic and English, linked to a skill item, measured as Rating 0 to 10 with target 10 unless the
/// maintainer sets another. A quantity without a target is left without one: its default is the skill item's own.
/// </summary>
internal sealed class ObjectiveRule(CatalogDbContext db) : IDefinitionRule
{
    private const int MaxSessions = 100;

    internal static readonly FieldError InvalidMasteryRule = new("attributes.masteryRule", "validation.invalid",
        $"A mastery rule is {{ sessions, consecutive }}: 1 to {MaxSessions} sessions, in a row or not.");

    private static readonly string[] WordingParts = [A.Condition, A.Criterion];
    private static readonly string[] Languages = ["ar", "en"];

    public string Type => CatalogDefinitions.Objective;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        JsonObject attributes = context.Attributes;
        List<FieldError> errors = [.. WordingErrors(attributes)];

        IReadOnlyList<Guid> skillItems = context.Links.GetValueOrDefault(CatalogDefinitions.SkillItemLinks) ?? [];
        if (skillItems.Count == 0)
        {
            errors.Add(new($"links.{CatalogDefinitions.SkillItemLinks}", "validation.required", "Link the objective to a skill item."));
        }

        attributes[A.MeasurementType] ??= CatalogDefinitions.RatingType;
        if (await TargetErrorAsync(attributes, skillItems, ct) is { } targetError)
        {
            errors.Add(new("attributes.target", targetError.Code, targetError.Detail));
        }

        if (attributes[A.MasteryRule] is { } rule && !IsMasteryRule(rule))
        {
            errors.Add(InvalidMasteryRule);
        }

        return new DefinitionRuleResult(errors);
    }

    private static IEnumerable<FieldError> WordingErrors(JsonObject attributes) =>
        from part in WordingParts
        from language in Languages
        where attributes[part]![language] is null
        select new FieldError($"attributes.{part}.{language}", "validation.required", "Write it in Arabic and in English.");

    private async Task<(string Code, string Detail)?> TargetErrorAsync(JsonObject attributes, IReadOnlyList<Guid> skillItems, CancellationToken ct)
    {
        decimal? target = attributes[A.Target]?.GetValue<decimal>();
        switch (attributes[A.MeasurementType]!.GetValue<string>())
        {
            case CatalogDefinitions.RatingType:
                target ??= CatalogDefinitions.HighestRating;
                attributes[A.Target] = target;
                return target is > CatalogDefinitions.LowestRating and <= CatalogDefinitions.HighestRating && target == decimal.Truncate(target.Value)
                    ? null
                    : ("validation.out_of_range", "The target of a rating is a whole number from 1 to 10.");

            case CatalogDefinitions.PercentCorrectType:
                return target switch
                {
                    null => ("validation.required", "A percent has no default target."),
                    > 0 and <= 100 => null,
                    _ => ("validation.out_of_range", "The target of a percent is above 0 and at most 100."),
                };

            default:
                return target is null && (await SkillItemQuantities.ReadAsync(db, skillItems, ct)).Count == 0
                    ? ("validation.required", "No linked skill item is a quantity, so the target has no default.")
                    : null;
        }
    }

    internal static bool IsMasteryRule(JsonNode node) =>
        node is JsonObject { Count: 2 } rule
        && rule["sessions"] is JsonValue sessions && sessions.GetValueKind() == JsonValueKind.Number
        && sessions.TryGetValue(out decimal count) && count is >= 1 and <= MaxSessions && count == decimal.Truncate(count)
        && rule["consecutive"] is JsonValue consecutive && consecutive.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
}
