using System.Text.Json;
using System.Text.Json.Nodes;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;

namespace Catalog.Application.Features.Checklists;

/// <summary>What the skill item of an item holds, to tell whether it changed.</summary>
internal sealed record SkillPart(
    LocalizedText? Name, string? Type, LocalizedText? Unit, decimal? Target, string? Direction, int? From, int? To, Guid? SkillArea)
{
    public static SkillPart Of(ChecklistItemInput i) => new(
        Texts.Clean(i.Name), Canonical(i.Type, CatalogDefinitions.SkillItemTypes), Texts.Clean(i.Unit), i.Target,
        Canonical(i.Direction, CatalogDefinitions.Directions), i.AgeFromMonths, i.AgeToMonths, i.SkillArea);

    public static SkillPart Of(ChecklistItem i) =>
        new(i.Name, i.Type, i.Unit, i.Target, i.Direction, i.AgeFromMonths, i.AgeToMonths, i.SkillArea.Id);

    private static string? Canonical(string? value, IReadOnlyList<string> values) =>
        string.IsNullOrWhiteSpace(value) ? null : values.FirstOrDefault(v => v.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? value;
}

/// <summary>How a quantity item is measured.</summary>
internal sealed record ItemQuantity(LocalizedText Unit, decimal Target, bool HigherIsBetter)
{
    /// <summary>Null for an item of another type.</summary>
    public static ItemQuantity? Of(SkillPart item) =>
        item is { Type: CatalogDefinitions.QuantityType, Unit: { } unit, Target: { } target, Direction: { } direction }
            ? new(unit, target, direction == CatalogDefinitions.HigherIsBetter)
            : null;
}

internal static class Texts
{
    /// <summary>Trimmed as the engine stores it. Null when neither language has any text.</summary>
    public static LocalizedText? Clean(LocalizedText? text)
    {
        LocalizedText clean = new(Clean(text?.Ar), Clean(text?.En));
        return clean is { Ar: null, En: null } ? null : clean;
    }

    public static JsonNode? Json(LocalizedText? text) => JsonSerializer.SerializeToNode(text, JsonSerializerOptions.Web);

    /// <summary>As if they came with a request: the engine reads parsed JSON.</summary>
    public static JsonObject AsSent(JsonObject attributes) => JsonNode.Parse(attributes.ToJsonString())!.AsObject();

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
