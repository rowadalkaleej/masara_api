using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.IepTemplates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>What a new IEP can be set up from: the active templates, and the one it starts on for a student's age.</summary>
internal sealed class IepTemplateEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog/iep-templates").WithTags("Catalog: iep-templates");

        g.MapGet("/offered", async (IQueryHandler<ListOfferedIepTemplatesQuery, IReadOnlyList<IepTemplate>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListOfferedIepTemplatesQuery(), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListOfferedIepTemplates");

        g.MapGet("/starting", async ([FromQuery] int ageMonths, IQueryHandler<GetStartingIepTemplateQuery, StartingIepTemplate> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new GetStartingIepTemplateQuery(ageMonths), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.GetStartingIepTemplate");
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}
