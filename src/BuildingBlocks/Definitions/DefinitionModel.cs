using System.Text.Json.Nodes;
using SharedKernel;

namespace BuildingBlocks.Definitions;

/// <summary>Whether a definition may be used for new assignments (v2:BR-020). Never a delete.</summary>
public enum DefinitionStatus
{
    Active = 0,
    Inactive = 1,
}

/// <summary>Where the content of a definition comes from. What is loaded from a file waits for a review, whoever loads it.</summary>
public enum DefinitionOrigin
{
    ByHand,
    Loaded,
}

/// <summary>
/// One organization-wide reference definition (a subject, a developmental domain, a skill, an assessment type, …).
/// Every definition type of a module shares this table (<c>&lt;schema&gt;.definitions</c>), told apart by
/// <see cref="Type"/>; what differs between types is described by its <see cref="DefinitionTypeSpec"/>:
/// the extra <see cref="Attributes"/>, the allowed parents and the link sets. Never hard-deleted once anything
/// refers to it (v2:BR-023).
/// </summary>
public sealed class ReferenceDefinition : IAuditable
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;

    private ReferenceDefinition()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The definition type key, <c>&lt;module&gt;.&lt;type&gt;</c> (<c>catalog.domain</c>).</summary>
    public string Type { get; private set; } = string.Empty;

    /// <summary>Upper-case, unique per type, immutable (decision D2).</summary>
    public string Code { get; private set; } = string.Empty;

    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }

    /// <summary>The parent definition (a grade's stage, a sub-category's category), of a type the spec allows.</summary>
    public Guid? ParentId { get; private set; }

    /// <summary>Display order among siblings (same type and parent), 1…n.</summary>
    public int Sequence { get; private set; }

    public DefinitionStatus Status { get; private set; }

    /// <summary>The type's extra fields as a JSON object (<c>jsonb</c>), validated against the spec.</summary>
    public string Attributes { get; private set; } = "{}";

    /// <summary>The links this definition owns, as a JSON object of sorted id arrays: an audited mirror of its
    /// rows in <c>definition_links</c>, so the History tab shows link changes as old → new.</summary>
    public string Links { get; private set; } = "{}";

    /// <summary>Professional review stamp (decision D8); cleared by any content change, except on types with
    /// <see cref="DefinitionTypeSpec.ReviewsImportsOnly"/>.</summary>
    public DateTimeOffset? ReviewedAt { get; private set; }

    public Guid? ReviewedBy { get; private set; }

    /// <summary>Content revision (decision D3): starts at 1 and grows when a revision-relevant field changes on a
    /// type with revisions. Always 1 on other types.</summary>
    public int Revision { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>, the <c>If-Match</c> token.</summary>
    public uint Version { get; private set; }

    public bool IsActive => Status == DefinitionStatus.Active;

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    internal static ReferenceDefinition CreateWithId(
        Guid id, string type, string code, Guid? parentId, int sequence, DateTimeOffset now, Guid? createdBy) => new()
    {
        Id = id,
        Type = type,
        Code = NormalizeCode(code),
        ParentId = parentId,
        Sequence = sequence,
        Status = DefinitionStatus.Active,
        Revision = 1,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>Sets the content fields. Returns whether anything changed, so callers can clear the review stamp.</summary>
    internal bool SetContent(string nameAr, string nameEn, string? descriptionAr, string? descriptionEn, string attributes)
    {
        string? dAr = Optional(descriptionAr);
        string? dEn = Optional(descriptionEn);
        bool attributesChanged = !SameJson(Attributes, attributes);
        bool changed = NameAr != nameAr.Trim() || NameEn != nameEn.Trim() || DescriptionAr != dAr || DescriptionEn != dEn
            || attributesChanged;
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        DescriptionAr = dAr;
        DescriptionEn = dEn;
        if (attributesChanged)
        {
            Attributes = attributes;
        }

        return changed;
    }

    /// <summary>Changes one extra field because the edit of another definition carries it along. Only for the apply step of an
    /// <see cref="IDefinitionRule"/>, whose check covers the new value.</summary>
    public void SetAttribute(string name, JsonNode? value)
    {
        JsonObject attributes = DefinitionAttributes.Parse(Attributes);
        attributes[name] = value;
        Attributes = DefinitionAttributes.Serialize(attributes);
    }

    internal bool SetLinks(string links)
    {
        if (SameJson(Links, links))
        {
            return false;
        }

        Links = links;
        return true;
    }

    /// <summary>By value: PostgreSQL returns <c>jsonb</c> with its own spacing and property order, so the texts differ
    /// where nothing changed, and the audit trail would report a change nobody made.</summary>
    private static bool SameJson(string stored, string given) => JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(given));

    internal void MoveTo(Guid? parentId, int sequence)
    {
        ParentId = parentId;
        Sequence = sequence;
    }

    internal void SetSequence(int sequence) => Sequence = sequence;

    internal void SetStatus(DefinitionStatus status) => Status = status;

    internal void MarkReviewed(Guid? userId, DateTimeOffset now)
    {
        ReviewedAt = now;
        ReviewedBy = userId;
    }

    internal void ClearReview()
    {
        ReviewedAt = null;
        ReviewedBy = null;
    }

    internal void BumpRevision() => Revision++;

    internal static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// One link between a definition (or another row of the module, such as a group) and a definition, possibly of
/// another module (<c>education.program → catalog.domain</c>). The queryable index behind link sets and "Used by";
/// the audited view of a definition's links is <see cref="ReferenceDefinition.Links"/>. No foreign keys: targets
/// in other schemas are checked through <see cref="IDefinitionDirectory"/>.
/// </summary>
public sealed class DefinitionLink
{
    private DefinitionLink()
    {
    }

    public Guid SourceId { get; private set; }
    public string SourceType { get; private set; } = string.Empty;

    /// <summary>The link set name on the source type (<c>domains</c>).</summary>
    public string Name { get; private set; } = string.Empty;

    public Guid TargetId { get; private set; }
    public string TargetType { get; private set; } = string.Empty;

    /// <summary>Given by the database and higher on every new link: the order in which the links of one target were made. A
    /// link removed and made again comes last.</summary>
    public long Number { get; private set; }

    public static DefinitionLink Create(Guid sourceId, string sourceType, string name, Guid targetId, string targetType) => new()
    {
        SourceId = sourceId,
        SourceType = sourceType,
        Name = name,
        TargetId = targetId,
        TargetType = targetType,
    };
}

/// <summary>An immutable snapshot of a definition's content at one revision (decision D3). Later modules store
/// <c>(definitionId, revision)</c> with results and goals so they keep their meaning after the definition changes.</summary>
public sealed class DefinitionRevision
{
    private DefinitionRevision()
    {
    }

    public Guid DefinitionId { get; private set; }
    public int Revision { get; private set; }

    /// <summary>JSON: names, descriptions, attributes and links at that revision.</summary>
    public string Content { get; private set; } = "{}";

    public string? ChangeNote { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    public static DefinitionRevision Create(Guid definitionId, int revision, string content, string? note, DateTimeOffset now, Guid? by) => new()
    {
        DefinitionId = definitionId,
        Revision = revision,
        Content = content,
        ChangeNote = ReferenceDefinition.Optional(note),
        CreatedAt = now,
        CreatedBy = by,
    };
}
