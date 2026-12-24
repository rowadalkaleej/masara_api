using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The objectives a skill item is offered with.</summary>
internal sealed class ObjectiveEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGroup("/api/v1/catalog").WithTags("Catalog: objectives")
            .MapGet("/skill-items/{id:guid}/objectives", async (Guid id,
                IQueryHandler<ListSkillItemObjectivesQuery, IReadOnlyList<SkillItemObjective>> h, CancellationToken ct) =>
            {
                Result<IReadOnlyList<SkillItemObjective>> result = await h.HandleAsync(new ListSkillItemObjectivesQuery(id), ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
            })
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListSkillItemObjectives");
}
