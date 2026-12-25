using BuildingBlocks.Definitions;
using Catalog.Contracts.Offer;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure;

internal sealed class PickedEntryDirectory(CatalogDbContext db) : IPickedEntryDirectory
{
    public async Task<IReadOnlySet<Guid>> KeepAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        Guid[] wanted = [.. ids.Distinct()];
        await db.KeepDefinitionsAsync(wanted, ct);
        return await db.Definitions.Where(d => wanted.Contains(d.Id)).Select(d => d.Id).ToHashSetAsync(ct);
    }
}
