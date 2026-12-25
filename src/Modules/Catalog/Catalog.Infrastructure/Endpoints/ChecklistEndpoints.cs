using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The checklist with its items. The list, the picker, the usage, the state and the review mark are the common
/// definition routes.</summary>
internal sealed class ChecklistEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog/checklists").WithTags("Catalog: checklists");

        g.MapPost("/", async (HttpContext http, [FromBody] ChecklistInput body, ICommandHandler<CreateChecklistCommand, ChecklistDetails> h, CancellationToken ct) =>
            {
                Result<ChecklistDetails> result = await h.HandleAsync(new CreateChecklistCommand(body), ct);
                return WithETag(http, result, c => TypedResults.Created($"/api/v1/catalog/checklists/{c.Id}", c));
            })
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.checklists.Create");

        g.MapGet("/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetChecklistQuery, ChecklistDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new GetChecklistQuery(id), ct), TypedResults.Ok))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.checklists.Get");

        g.MapPut("/{id:guid}", async (Guid id, HttpContext http, [FromBody] ChecklistInput body,
                ICommandHandler<UpdateChecklistCommand, ChecklistDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new UpdateChecklistCommand(id, body, IfMatch.Read(http.Request)), ct), TypedResults.Ok))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.checklists.Update");

        g.MapGet("/{id:guid}/versions", async (Guid id, IQueryHandler<ListChecklistVersionsQuery, IReadOnlyList<ChecklistVersionSummary>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListChecklistVersionsQuery(id), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.checklists.Versions");

        g.MapGet("/{id:guid}/versions/{number:int}", async (Guid id, int number, IQueryHandler<GetChecklistVersionQuery, ChecklistVersionDetails> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new GetChecklistVersionQuery(id, number), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.checklists.Version");
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    private static IResult WithETag(HttpContext http, Result<ChecklistDetails> result, Func<ChecklistDetails, IResult> ok)
    {
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        IfMatch.WriteETag(http.Response, result.Value!.Version);
        return ok(result.Value);
    }
}
