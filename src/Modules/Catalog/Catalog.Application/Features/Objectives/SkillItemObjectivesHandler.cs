using BuildingBlocks.Messaging;
using Catalog.Contracts.Objectives;
using Catalog.Domain;
using SharedKernel;

namespace Catalog.Application.Features.Objectives;

internal sealed class ListSkillItemObjectivesHandler(ISkillItemDirectory skillItems)
    : IQueryHandler<ListSkillItemObjectivesQuery, IReadOnlyList<SkillItemObjective>>
{
    public async Task<Result<IReadOnlyList<SkillItemObjective>>> HandleAsync(ListSkillItemObjectivesQuery query, CancellationToken ct = default) =>
        (await skillItems.GetObjectivesAsync([query.SkillItemId], ct)).TryGetValue(query.SkillItemId, out IReadOnlyList<SkillItemObjective>? objectives)
            ? Result.Success(objectives)
            : CatalogErrors.SkillItemNotFound;
}
