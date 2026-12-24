using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharedKernel;

namespace BuildingBlocks.Definitions;

/// <summary>The outcome of checking a definition's attributes against its spec.</summary>
public sealed record NormalizedAttributes(JsonObject Values, IReadOnlyDictionary<string, Guid> References, IReadOnlyList<FieldError> Errors);

/// <summary>
/// Validates and normalizes a definition's extra attributes against its <see cref="DefinitionTypeSpec"/>: unknown
/// names are refused, strings trimmed, enum values matched case-insensitively to their canonical spelling, sets sorted
/// in the spec's order, empty values dropped, and references checked through the directory (a reference newly set
/// must be active, FR-DEF-08). Field names in errors are <c>attributes.&lt;name&gt;</c>.
/// </summary>
public static class DefinitionAttributes
{
    public static async Task<NormalizedAttributes> NormalizeAsync(
        DefinitionTypeSpec spec, JsonObject? input, JsonObject? previous, IDefinitionDirectory directory, CancellationToken ct)
    {
        JsonObject result = [];
        Dictionary<string, Guid> references = new(StringComparer.Ordinal);
        List<FieldError> errors = [];
        input ??= [];

        foreach (string name in input.Select(p => p.Key))
        {
            if (spec.Attribute(name) is null)
            {
                errors.Add(new FieldError($"attributes.{name}", "validation.unknown", $"Unknown attribute '{name}'."));
            }
        }

        foreach (AttributeSpec attribute in spec.Attributes)
        {
            string field = $"attributes.{attribute.Name}";
            JsonNode? node = input[attribute.Name];
            if (IsEmpty(node))
            {
                if (attribute.Required)
                {
                    errors.Add(new FieldError(field, "validation.required", "This field is required."));
                }
                else if (attribute.Kind == AttributeKind.Boolean)
                {
                    result[attribute.Name] = false;
                }

                continue;
            }

            (JsonNode? value, string? error) = Normalize(attribute, node!);
            if (error is not null)
            {
                errors.Add(new FieldError(field, error, Detail(error, attribute)));
                continue;
            }

            if (attribute.Kind == AttributeKind.Reference)
            {
                references[attribute.Name] = Guid.Parse(value!.GetValue<string>());
            }

            result[attribute.Name] = value;
        }

        if (references.Count > 0)
        {
            IReadOnlyList<DefinitionSummary> targets = await directory.GetManyAsync(references.Values, ct);
            foreach ((string name, Guid id) in references)
            {
                AttributeSpec attribute = spec.Attribute(name)!;
                DefinitionSummary? target = targets.FirstOrDefault(t => t.Id == id);
                string field = $"attributes.{name}";
                if (target is null || !string.Equals(target.Type, attribute.TargetType, StringComparison.Ordinal))
                {
                    errors.Add(new FieldError(field, "validation.reference_not_found", "The referenced definition does not exist."));
                }
                else if (!target.IsEffectivelyActive && !attribute.MayBeInactive && previous?[name]?.GetValue<string>() != id.ToString())
                {
                    errors.Add(new FieldError(field, "validation.reference_inactive", "The referenced definition is inactive."));
                }
            }
        }

        return new NormalizedAttributes(result, references, errors);
    }

    /// <summary>Canonical JSON text, so an unchanged value compares equal (property order follows the spec).</summary>
    public static string Serialize(JsonObject values) => values.ToJsonString();

    public static JsonObject Parse(string json) =>
        JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject ?? [];

    private static bool IsEmpty(JsonNode? node) => node switch
    {
        null => true,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => string.IsNullOrWhiteSpace(v.GetValue<string>()),
        JsonArray a => a.Count == 0,
        JsonObject o => o.All(p => IsEmpty(p.Value)),
        _ => false,
    };

    private static (JsonNode? Value, string? Error) Normalize(AttributeSpec attribute, JsonNode node)
    {
        switch (attribute.Kind)
        {
            case AttributeKind.LocalizedText:
                if (node is not JsonObject text)
                {
                    return (null, "validation.invalid");
                }

                JsonObject localized = [];
                foreach ((string key, JsonNode? part) in text)
                {
                    if (key is not ("ar" or "en"))
                    {
                        return (null, "validation.invalid");
                    }

                    if (IsEmpty(part))
                    {
                        continue;
                    }

                    if (part is not JsonValue pv || pv.GetValueKind() != JsonValueKind.String)
                    {
                        return (null, "validation.invalid");
                    }

                    string trimmed = pv.GetValue<string>().Trim();
                    if (trimmed.Length > attribute.MaxLength)
                    {
                        return (null, "validation.too_long");
                    }

                    localized[key] = trimmed;
                }

                JsonObject ordered = [];
                foreach (string key in new[] { "ar", "en" })
                {
                    if (localized[key] is { } v)
                    {
                        ordered[key] = v.GetValue<string>();
                    }
                }

                return (ordered, null);

            case AttributeKind.Text:
                if (node is not JsonValue sv || sv.GetValueKind() != JsonValueKind.String)
                {
                    return (null, "validation.invalid");
                }

                string s = sv.GetValue<string>().Trim();
                return s.Length > attribute.MaxLength ? (null, "validation.too_long") : (JsonValue.Create(s), null);

            case AttributeKind.WholeNumber:
                if (node is not JsonValue iv || iv.GetValueKind() != JsonValueKind.Number || !iv.TryGetValue(out decimal ivd) || ivd != decimal.Truncate(ivd))
                {
                    return (null, "validation.invalid");
                }

                return InRange(attribute, ivd) ? (JsonValue.Create((long)ivd), null) : (null, "validation.out_of_range");

            case AttributeKind.DecimalNumber:
                if (node is not JsonValue dv || dv.GetValueKind() != JsonValueKind.Number || !dv.TryGetValue(out decimal dvd))
                {
                    return (null, "validation.invalid");
                }

                return InRange(attribute, dvd) ? (JsonValue.Create(dvd), null) : (null, "validation.out_of_range");

            case AttributeKind.Boolean:
                return node is JsonValue bv && bv.GetValueKind() is JsonValueKind.True or JsonValueKind.False
                    ? (JsonValue.Create(bv.GetValue<bool>()), null)
                    : (null, "validation.invalid");

            case AttributeKind.Enum:
                return Canonical(attribute, node) is { } canonical ? (JsonValue.Create(canonical), null) : (null, "validation.invalid");

            case AttributeKind.EnumSet:
                if (node is not JsonArray array)
                {
                    return (null, "validation.invalid");
                }

                HashSet<string> chosen = new(StringComparer.Ordinal);
                foreach (JsonNode? item in array)
                {
                    if (item is null || Canonical(attribute, item) is not { } value)
                    {
                        return (null, "validation.invalid");
                    }

                    chosen.Add(value);
                }

                return (new JsonArray([.. attribute.Values.Where(chosen.Contains).Select(v => (JsonNode)JsonValue.Create(v))]), null);

            case AttributeKind.Duration:
                if (node is not JsonObject duration || duration["value"] is not JsonValue nv || nv.GetValueKind() != JsonValueKind.Number
                    || !nv.TryGetValue(out decimal n) || n != decimal.Truncate(n) || duration["unit"] is not { } unitNode
                    || Canonical(attribute, unitNode) is not { } unit || duration.Count != 2)
                {
                    return (null, "validation.invalid");
                }

                return InRange(attribute, n)
                    ? (new JsonObject { ["value"] = (long)n, ["unit"] = unit }, null)
                    : (null, "validation.out_of_range");

            case AttributeKind.Reference:
                return node is JsonValue rv && rv.GetValueKind() == JsonValueKind.String && Guid.TryParse(rv.GetValue<string>(), out Guid id)
                    ? (JsonValue.Create(id.ToString()), null)
                    : (null, "validation.invalid");

            case AttributeKind.Json:
                return (node.DeepClone(), null);

            default:
                return (null, "validation.invalid");
        }
    }

    private static bool InRange(AttributeSpec attribute, decimal value) =>
        (attribute.Min is not { } min || value >= min) && (attribute.Max is not { } max || value <= max);

    private static string? Canonical(AttributeSpec attribute, JsonNode node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String
            ? attribute.Values.FirstOrDefault(x => string.Equals(x, v.GetValue<string>().Trim(), StringComparison.OrdinalIgnoreCase))
            : null;

    private static string Detail(string code, AttributeSpec attribute) => code switch
    {
        "validation.too_long" => string.Create(CultureInfo.InvariantCulture, $"At most {attribute.MaxLength} characters."),
        "validation.out_of_range" => string.Create(CultureInfo.InvariantCulture, $"Must be between {attribute.Min} and {attribute.Max}."),
        _ => attribute.Values.Count > 0 ? $"One of: {string.Join(", ", attribute.Values)}." : "The value is not valid.",
    };
}
