using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts;
using Catalog.Contracts.Rating;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Rating;

/// <summary>Every meaning is returned, whatever its state: the scale has no missing part.</summary>
internal sealed class GetRatingScaleHandler(CatalogDbContext db) : IQueryHandler<GetRatingScaleQuery, RatingScale>
{
    public async Task<Result<RatingScale>> HandleAsync(GetRatingScaleQuery query, CancellationToken ct = default)
    {
        List<ReferenceDefinition> rows = await db.Definitions.AsNoTracking().Where(d => d.Type == CatalogDefinitions.RatingMeaning).ToListAsync(ct);
        return new RatingScale(CatalogDefinitions.LowestRating, CatalogDefinitions.HighestRating, [.. rows.Select(ToMeaning).OrderBy(m => m.From)]);
    }

    private static RatingMeaning ToMeaning(ReferenceDefinition d)
    {
        JsonObject part = DefinitionAttributes.Parse(d.Attributes);
        return new(d.Id, part[A.From]!.GetValue<int>(), part[A.To]!.GetValue<int>(), d.NameAr, d.NameEn, d.ReviewedAt is not null, d.Version);
    }
}
