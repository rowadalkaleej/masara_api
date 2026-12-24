using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.StandardSet;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The standard set: the entries offered to every student, whatever their diagnoses.</summary>
internal sealed class StandardSetEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog").WithTags("Catalog: standard set");

        g.MapGet("/standard-set", async (IQueryHandler<GetStandardSetQuery, StandardSetPage> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new GetStandardSetQuery(), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.GetStandardSet");

        g.MapPut("/standard-set/{entryId:guid}", async (Guid entryId, ICommandHandler<SetStandardEntryCommand> h, CancellationToken ct) =>
                NoContent(await h.HandleAsync(new SetStandardEntryCommand(entryId, true), ct)))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.AddToStandardSet");

        g.MapDelete("/standard-set/{entryId:guid}", async (Guid entryId, ICommandHandler<SetStandardEntryCommand> h, CancellationToken ct) =>
                NoContent(await h.HandleAsync(new SetStandardEntryCommand(entryId, false), ct)))
            .RequirePermission(CatalogPermissions.SpecialEducationManage).WithName("Catalog.RemoveFromStandardSet");

        g.MapGet("/disciplines/{id:guid}/standard-skill-items", async (Guid id,
                IQueryHandler<ListStandardSkillItemsQuery, IReadOnlyList<StandardEntry>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListStandardSkillItemsQuery(id), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListStandardSkillItems");
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    private static IResult NoContent(Result result) => result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
}
