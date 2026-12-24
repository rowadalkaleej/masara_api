using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.OwnText;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>Own text waiting for the Head Supervisor's decision to join the catalog. Nobody else sees the list.</summary>
internal sealed class OwnTextEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog/own-text").WithTags("Catalog: own text");

        g.MapGet("/", async ([FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListOwnTextQuery, PageResponse<OwnTextItem>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListOwnTextQuery(page ?? 1, pageSize ?? 50), ct)))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.ListOwnText");

        g.MapPost("/{id:guid}/decision", async (Guid id, [FromBody] OwnTextDecisionInput body,
                ICommandHandler<DecideOwnTextCommand, OwnTextDecided> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new DecideOwnTextCommand(id, body), ct)))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.DecideOwnText");
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}
