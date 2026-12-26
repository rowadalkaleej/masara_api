using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts.Objectives;
using Catalog.Domain;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Objectives;

internal sealed class ListSkillItemObjectivesHandler(ISkillItemDirectory skillItems)
    : IQueryHandler<ListSkillItemObjectivesQuery, IReadOnlyList<SkillItemObjective>>
{
    public async Task<Result<IReadOnlyList<SkillItemObjective>>> HandleAsync(ListSkillItemObjectivesQuery query, CancellationToken ct = default) =>
        (await skillItems.GetObjectivesAsync([query.SkillItemId], ct)).TryGetValue(query.SkillItemId, out IReadOnlyList<SkillItemObjective>? objectives)
            ? Result.Success(objectives)
            : CatalogErrors.SkillItemNotFound;
}

/// <summary>The targets of the skill items that are a quantity.</summary>
internal static class SkillItemTargets
{
    public static async Task<Dictionary<Guid, decimal>> ReadAsync(CatalogDbContext db, IReadOnlyCollection<Guid> skillItems, CancellationToken ct)
    {
        Guid[] ids = [.. skillItems];
        var rows = await db.Definitions.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Attributes }).ToListAsync(ct);
        return rows.Select(r => (r.Id, Target: DefinitionAttributes.Parse(r.Attributes)[A.Target]?.GetValue<decimal>()))
            .Where(r => r.Target is not null).ToDictionary(r => r.Id, r => r.Target!.Value);
    }
}
