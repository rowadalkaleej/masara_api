using BuildingBlocks.Erasure;
using BuildingBlocks.Persistence;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Application.Features.Erasure;

/// <summary>The objectives that somebody wrote in their own words on an IEP of the student. One that joined the catalog stays there: it is worded for everyone.
/// After the Iep module, which says which IEPs went.</summary>
internal sealed class OwnTextEraser(CatalogDbContext db) : IStudentEraser
{
    public int Order => 10;

    public async Task EraseAsync(StudentErasure erasure, CancellationToken ct)
    {
        await AmbientTransactions.EnlistAsync(db, ct);
        Guid[] ieps = [.. erasure.Ids];
        erasure.Removed(await db.OwnTextObjectives.Where(o => ieps.Contains(o.IepId)).Select(o => o.Id).ToListAsync(ct));
        await db.OwnTextObjectives.Where(o => ieps.Contains(o.IepId)).ExecuteDeleteAsync(ct);
    }
}
