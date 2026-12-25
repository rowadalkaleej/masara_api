using System.Text.Json;

namespace Catalog.Contracts.Entries;

/// <summary>The entries of one kind on a page that lists several kinds, by code. <see cref="Segment"/> is the kind's route
/// under <c>/catalog</c>.</summary>
public sealed record CatalogEntryKind(string Type, string Segment, IReadOnlyList<CatalogEntry> Entries);

/// <summary>An entry of any kind, as a page that lists several kinds shows it.</summary>
public sealed record CatalogEntry(
    Guid Id, string Code, string NameAr, string NameEn, Guid? ParentId, bool IsActive, bool IsEffectivelyActive, bool IsReviewed, JsonElement Attributes);
