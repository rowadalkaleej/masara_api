using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace BuildingBlocks.Definitions;

/// <summary>
/// The messages of the definition engine. Every message is generic over a module marker type
/// (<c>CatalogDefinitions</c>, <c>EducationDefinitions</c>) so each module registers its own closed handler types and
/// the CQRS pipeline never mixes modules (see <see cref="ModuleCqrsRegistration"/>). <c>Type</c> is the definition
/// type key (<c>catalog.domain</c>).
/// </summary>
public sealed record ListDefinitionsQuery<TModule>(string Type, DefinitionListFilter Filter) : IQuery<PageResponse<DefinitionListItem>>;

/// <summary>List filters (requirements FR-DEF-06). <see cref="AncestorId"/> matches every definition below it, at
/// any depth and of any type (skills of a domain); <see cref="ParentId"/> only direct children.</summary>
public sealed record DefinitionListFilter
{
    public string? Search { get; init; }
    public bool? Active { get; init; }

    /// <summary><c>needed</c> or <c>done</c>, on reviewable types.</summary>
    public string? Review { get; init; }

    public Guid? ParentId { get; init; }
    public bool RootsOnly { get; init; }
    public Guid? AncestorId { get; init; }

    /// <summary>Equality filters on the type's <see cref="DefinitionTypeSpec.FilterAttributes"/>.</summary>
    public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();

    /// <summary><c>code</c>, <c>nameAr</c>, <c>nameEn</c>, <c>sequence</c> or <c>createdAt</c>; leading <c>-</c> descends.</summary>
    public string? Sort { get; init; }

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

public sealed record GetDefinitionQuery<TModule>(string Type, Guid Id) : IQuery<DefinitionDetails>;

/// <summary>Picker items: active and effectively active only unless <see cref="IncludeInactive"/>; <see cref="Ids"/>
/// returns exactly those (for showing existing selections, inactive ones included).</summary>
public sealed record LookupDefinitionsQuery<TModule>(
    string Type, string? Search, Guid? ParentId, Guid? AncestorId, bool IncludeInactive, IReadOnlyList<Guid>? Ids, int Limit = 50)
    : IQuery<IReadOnlyList<DefinitionSummary>>;

/// <summary>The definitions with these ids, of any type of the module and in any state: a screen that names what it only
/// has the ids of (a history). An id the module does not have is left out.</summary>
public sealed record NameDefinitionsQuery<TModule>(IReadOnlyList<Guid> Ids) : IQuery<IReadOnlyList<DefinitionSummary>>;

public sealed record DefinitionUsageQuery<TModule>(string Type, Guid Id) : IQuery<IReadOnlyList<UsageCount>>;

public sealed record ListDefinitionRevisionsQuery<TModule>(string Type, Guid Id) : IQuery<IReadOnlyList<DefinitionRevisionItem>>;

public sealed record GetDefinitionRevisionQuery<TModule>(string Type, Guid Id, int Revision) : IQuery<DefinitionRevisionItem>;

public sealed record CreateDefinitionCommand<TModule>(string Type, DefinitionInput Input) : ICommand<DefinitionDetails>;

public sealed record UpdateDefinitionCommand<TModule>(string Type, Guid Id, DefinitionInput Input, uint? ExpectedVersion)
    : ICommand<DefinitionDetails>;

public sealed record SetDefinitionStatusCommand<TModule>(string Type, Guid Id, bool Active) : ICommand<DefinitionDetails>;

public sealed record ReviewDefinitionCommand<TModule>(string Type, Guid Id) : ICommand<DefinitionDetails>;

public sealed record DeleteDefinitionCommand<TModule>(string Type, Guid Id) : ICommand;

/// <summary>Renumbers the children of <see cref="ParentId"/> (roots when null) 1…n in the given order. The list must
/// hold exactly the current siblings.</summary>
public sealed record ReorderDefinitionsCommand<TModule>(string Type, Guid? ParentId, IReadOnlyList<Guid> OrderedIds) : ICommand;

/// <summary>The body of create and update. <see cref="Code"/> is read on create only (decision D2). On update every
/// field is replaced: a missing attribute is cleared, a missing link set is left as it is.</summary>
public record DefinitionInput
{
    public string? Code { get; init; }
    public string? NameAr { get; init; }
    public string? NameEn { get; init; }
    public string? DescriptionAr { get; init; }
    public string? DescriptionEn { get; init; }
    public Guid? ParentId { get; init; }
    public JsonObject? Attributes { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<Guid>>? Links { get; init; }

    /// <summary>Stored with a new revision on revisioned types.</summary>
    public string? ChangeNote { get; init; }
}

/// <summary>A definition as other modules and pickers see it. <see cref="IsEffectivelyActive"/> is false when it or
/// any ancestor is inactive (FR-DEF-03).</summary>
public sealed record DefinitionSummary(
    Guid Id, string Type, string Code, string NameAr, string NameEn, Guid? ParentId, int Sequence, bool IsActive, bool IsEffectivelyActive);

public sealed record DefinitionListItem(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    Guid? ParentId,
    int Sequence,
    bool IsActive,
    bool IsEffectivelyActive,
    bool IsReviewed,
    int Revision,
    int ChildCount,
    JsonElement Attributes,
    DateTimeOffset CreatedAt)
{
    /// <summary>The link sets with <see cref="LinkSpec.InLists"/>, the empty ones included.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<DefinitionSummary>> Links { get; init; } = new Dictionary<string, IReadOnlyList<DefinitionSummary>>();
}

public record DefinitionDetails(
    Guid Id,
    string Type,
    string Code,
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    Guid? ParentId,
    IReadOnlyList<DefinitionSummary> Ancestors,
    int Sequence,
    bool IsActive,
    bool IsEffectivelyActive,
    JsonElement Attributes,
    IReadOnlyDictionary<string, IReadOnlyList<DefinitionSummary>> References,
    IReadOnlyDictionary<string, IReadOnlyList<DefinitionSummary>> Links,
    DateTimeOffset? ReviewedAt,
    Guid? ReviewedBy,
    string? ReviewedByName,
    string? ReviewedByNameEn,
    int Revision,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    uint Version)
{
    /// <summary>What <see cref="IDefinitionWarnings"/> finds missing. Never a reason to refuse the definition.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record DefinitionRevisionItem(
    int Revision, JsonElement Content, string? ChangeNote, DateTimeOffset CreatedAt, Guid? CreatedBy, string? CreatedByName, string? CreatedByNameEn);

/// <summary>How many rows of one kind refer to a definition (FR-DEF-07). <see cref="Kind"/> is a definition type key
/// (children, <c>catalog.skill</c>), a link set (<c>education.program.domains</c>) or a table
/// (<c>education.groups</c>); the screens translate it.</summary>
public sealed record UsageCount(string Kind, int Count);
