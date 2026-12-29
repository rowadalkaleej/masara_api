using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Application.Features.Entries;

/// <summary>What every reader of stored entries does with a row and its extra fields.</summary>
internal static class EntryReads
{
    public static async Task<Dictionary<Guid, ReferenceDefinition>> ByIdAsync(CatalogDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        Guid[] wanted = [.. ids.Distinct()];
        return await db.Definitions.AsNoTracking().Where(d => wanted.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
    }

    public static EntryName Name(ReferenceDefinition d) => new(d.Id, d.Code, d.NameAr, d.NameEn);

    /// <summary>The entry as an edit form would send it back unchanged. Link sets left out stay as they are.</summary>
    public static DefinitionInput InputOf(ReferenceDefinition entry) => new()
    {
        NameAr = entry.NameAr,
        NameEn = entry.NameEn,
        DescriptionAr = entry.DescriptionAr,
        DescriptionEn = entry.DescriptionEn,
        ParentId = entry.ParentId,
        Attributes = DefinitionAttributes.Parse(entry.Attributes),
    };

    /// <summary>The entry a field refers to.</summary>
    public static Guid? IdOf(JsonObject attributes, string name) => attributes[name]?.GetValue<string>() is { } id ? Guid.Parse(id) : null;

    public static LocalizedText? Text(JsonObject attributes, string name) => attributes[name].Deserialize<LocalizedText>(JsonSerializerOptions.Web);
}
