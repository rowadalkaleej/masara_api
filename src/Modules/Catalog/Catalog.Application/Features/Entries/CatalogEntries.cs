using System.Text.Json;
using BuildingBlocks.Definitions;
using Catalog.Contracts.Entries;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Application.Features.Entries;

/// <summary>Reads entries of several kinds for a page or an offer.</summary>
internal static class CatalogEntries
{
    /// <summary>The rows by type, each in the order of its code.</summary>
    public static async Task<ILookup<string, CatalogEntry>> ReadAsync(CatalogDbContext db, IQueryable<ReferenceDefinition> wanted, CancellationToken ct)
    {
        List<ReferenceDefinition> rows = await wanted.OrderBy(d => d.Code).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(db.Definitions, rows, ct);
        return rows.ToLookup(d => d.Type, d => new CatalogEntry(
            d.Id, d.Code, d.NameAr, d.NameEn, d.ParentId, d.IsActive, effective[d.Id], d.ReviewedAt is not null, JsonElement.Parse(d.Attributes)));
    }
}
