using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.Gaps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The missing links of the whole catalog, each with the entry to fix.</summary>
internal sealed class CatalogGapEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGroup("/api/v1/catalog").WithTags("Catalog: gaps")
            .MapGet("/gaps", async (IQueryHandler<ListCatalogGapsQuery, IReadOnlyList<CatalogGap>> h, CancellationToken ct) =>
            {
                Result<IReadOnlyList<CatalogGap>> result = await h.HandleAsync(new ListCatalogGapsQuery(), ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
            })
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListGaps");
}
