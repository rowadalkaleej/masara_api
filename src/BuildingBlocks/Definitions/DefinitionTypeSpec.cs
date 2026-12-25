namespace BuildingBlocks.Definitions;

/// <summary>The kind of value an extra attribute of a definition type holds.</summary>
public enum AttributeKind
{
    /// <summary><c>{ "ar": "…", "en": "…" }</c>, each optional unless the attribute is required (then at least one).</summary>
    LocalizedText,

    /// <summary>A plain string.</summary>
    Text,

    WholeNumber,
    DecimalNumber,
    Boolean,

    /// <summary>One of <see cref="AttributeSpec.Values"/>.</summary>
    Enum,

    /// <summary>A set of <see cref="AttributeSpec.Values"/> (JSON array, stored sorted).</summary>
    EnumSet,

    /// <summary><c>{ "value": n, "unit": "Weeks" }</c> with a unit from <see cref="AttributeSpec.Values"/>.</summary>
    Duration,

    /// <summary>The id of a definition of <see cref="AttributeSpec.TargetType"/> (checked through the directory).</summary>
    Reference,

    /// <summary>Any JSON value, validated by the type's <see cref="IDefinitionRule"/>.</summary>
    Json,
}

/// <summary>One extra field of a definition type (decision: attributes are typed by spec, stored as <c>jsonb</c>).</summary>
public sealed record AttributeSpec(string Name, AttributeKind Kind)
{
    public bool Required { get; init; }
    public int MaxLength { get; init; } = 2000;
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    public IReadOnlyList<string> Values { get; init; } = [];
    public string? TargetType { get; init; }

    /// <summary>For a reference: whether it may newly name an inactive definition, one that is prepared before it is
    /// activated.</summary>
    public bool MayBeInactive { get; init; }

    public static AttributeSpec Localized(string name, bool required = false, int maxLength = 2000) =>
        new(name, AttributeKind.LocalizedText) { Required = required, MaxLength = maxLength };

    public static AttributeSpec Text(string name, int maxLength, bool required = false) =>
        new(name, AttributeKind.Text) { Required = required, MaxLength = maxLength };

    public static AttributeSpec Whole(string name, int min, int max, bool required = false) =>
        new(name, AttributeKind.WholeNumber) { Required = required, Min = min, Max = max };

    public static AttributeSpec Bool(string name) => new(name, AttributeKind.Boolean);

    public static AttributeSpec OneOf(string name, IReadOnlyList<string> values, bool required = false) =>
        new(name, AttributeKind.Enum) { Required = required, Values = values };

    public static AttributeSpec SetOf(string name, IReadOnlyList<string> values) =>
        new(name, AttributeKind.EnumSet) { Values = values };

    public static AttributeSpec Duration(string name, IReadOnlyList<string> units, int min = 1, int max = 1000) =>
        new(name, AttributeKind.Duration) { Values = units, Min = min, Max = max };

    public static AttributeSpec Ref(string name, string targetType, bool required = false) =>
        new(name, AttributeKind.Reference) { TargetType = targetType, Required = required };

    public static AttributeSpec AnyJson(string name, bool required = false) =>
        new(name, AttributeKind.Json) { Required = required };
}

/// <summary>
/// A named set of links from a definition to definitions of <see cref="TargetType"/> (a program's domains). An
/// <see cref="InverseOf"/> link set reads and edits the same rows from the target side (an intervention's plan
/// types are the plan types whose <c>interventions</c> link to it), so a relation is stored once and editable
/// from both forms.
/// </summary>
public sealed record LinkSpec(string Name, string TargetType)
{
    /// <summary>For an inverse set: the owning type and its link set name.</summary>
    public (string SourceType, string Name)? InverseOf { get; init; }

    public bool IsInverse => InverseOf is not null;

    /// <summary>The rows of the type's list name the linked definitions too, not only the definition itself. For a set the
    /// type owns.</summary>
    public bool InLists { get; init; }

    public static LinkSpec To(string name, string targetType) => new(name, targetType);

    /// <summary>Links owned by <paramref name="sourceType"/>'s <paramref name="sourceName"/> set that point here,
    /// seen from this side. <paramref name="sourceType"/> is the target type of this view.</summary>
    public static LinkSpec Inverse(string name, string sourceType, string sourceName) =>
        new(name, sourceType) { InverseOf = (sourceType, sourceName) };
}

/// <summary>
/// Everything the definition engine needs to know about one definition type: its key, route, permissions, the
/// parents it may have, its extra attributes and link sets, whether it is ordered, reviewable and revisioned.
/// The engine (<see cref="DefinitionEngine{TModule, TContext}"/>) applies the common rules (requirements §1); a type's own
/// cross-field rules are <see cref="IDefinitionRule"/>s.
/// </summary>
public sealed record DefinitionTypeSpec(string Key, string Segment, string ViewPermission, string ManagePermission)
{
    /// <summary>The module prefix of <see cref="Key"/> (<c>catalog</c>).</summary>
    public string Module => Key[..Key.IndexOf('.', StringComparison.Ordinal)];

    /// <summary>Error code prefix: <c>catalog.skill_categories</c>.</summary>
    public string ErrorPrefix => $"{Module}.{Segment.Replace('-', '_')}";

    /// <summary>Siblings have a display order the user sets (drag and drop, <c>PUT …/order</c>).</summary>
    public bool Ordered { get; init; }

    /// <summary>Types a parent may have. Empty: no parent. Containing <see cref="Key"/>: a tree of this type.</summary>
    public IReadOnlyList<string> ParentTypes { get; init; } = [];

    public bool ParentRequired { get; init; }

    /// <summary>Maximum number of levels of this type in a chain (a root is depth 1).</summary>
    public int MaxDepth { get; init; } = 1;

    /// <summary>The permission that may stamp a definition as reviewed (decision D8); null: not reviewable.</summary>
    public string? ReviewPermission { get; init; }

    /// <summary>Only a seeded or loaded entry waits for a review: one created by hand starts reviewed, and an edit
    /// leaves the mark as it is. Otherwise every entry starts unreviewed and a content change clears the stamp.</summary>
    public bool ReviewsImportsOnly { get; init; }

    /// <summary>Whether the common create, read and edit routes of one entry are mapped for this type. Without them the
    /// module maps its own, for an entry that is more than its definition.</summary>
    public bool HasEntryRoutes { get; init; } = true;

    /// <summary>Whether the activate and deactivate routes are mapped for this type. Without them every entry stays
    /// active.</summary>
    public bool HasStatusRoutes { get; init; } = true;

    /// <summary>Whether the delete route is mapped for this type. Without it, entries of this type are never deleted.</summary>
    public bool HasDeleteRoute { get; init; } = true;

    /// <summary>Who may delete an entry nothing uses, when that is not everyone who may manage it.</summary>
    public string DeletePermission { get => field ?? ManagePermission; init; }

    /// <summary>Content changes create immutable revisions (decision D3).</summary>
    public bool Revisioned { get; init; }

    public IReadOnlyList<AttributeSpec> Attributes { get; init; } = [];
    public IReadOnlyList<LinkSpec> Links { get; init; } = [];

    /// <summary>Whether two siblings may not share a name. False where the name is a sentence, not a label: the same goal
    /// is written for two subjects.</summary>
    public bool HasUniqueNames { get; init; } = true;

    /// <summary>Attributes that answer equality filters on the list (<c>?mode=Group</c>).</summary>
    public IReadOnlyList<string> FilterAttributes { get; init; } = [];

    public bool Reviewable => ReviewPermission is not null;

    public AttributeSpec? Attribute(string name) =>
        Attributes.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.Ordinal));

    public LinkSpec? Link(string name) => Links.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.Ordinal));
}

/// <summary>The definition types of one module, by key and by route segment.</summary>
public sealed class DefinitionTypeRegistry
{
    private readonly Dictionary<string, DefinitionTypeSpec> byKey;
    private readonly Dictionary<string, DefinitionTypeSpec> bySegment;

    public DefinitionTypeRegistry(string module, IEnumerable<DefinitionTypeSpec> specs)
    {
        Module = module;
        All = [.. specs];
        if (All.Any(s => s.Module != module))
        {
            throw new InvalidOperationException($"Every {module} definition type key must start with '{module}.'.");
        }

        byKey = All.ToDictionary(s => s.Key, StringComparer.Ordinal);
        bySegment = All.ToDictionary(s => s.Segment, StringComparer.Ordinal);
    }

    public string Module { get; }
    public IReadOnlyList<DefinitionTypeSpec> All { get; }

    public DefinitionTypeSpec? ByKey(string key) => byKey.GetValueOrDefault(key);

    public DefinitionTypeSpec? BySegment(string segment) => bySegment.GetValueOrDefault(segment);

    public DefinitionTypeSpec Get(string key) =>
        byKey.TryGetValue(key, out DefinitionTypeSpec? spec) ? spec : throw new InvalidOperationException($"Unknown definition type {key}.");
}
