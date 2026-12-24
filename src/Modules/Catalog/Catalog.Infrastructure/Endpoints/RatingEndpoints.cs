using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.Rating;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The 0 to 10 scale with its meanings. A text is edited at <c>PUT /api/v1/catalog/rating-meanings/{id}</c>, a
/// common definition route.</summary>
internal sealed class RatingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/catalog/rating-scale", async (IQueryHandler<GetRatingScaleQuery, RatingScale> h, CancellationToken ct) =>
            {
                Result<RatingScale> result = await h.HandleAsync(new GetRatingScaleQuery(), ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
            })
            .RequirePermission(CatalogPermissions.View).WithTags("Catalog: rating scale").WithName("Catalog.GetRatingScale");
}
