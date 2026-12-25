using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using static Catalog.Infrastructure.Endpoints.EndpointResults;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>The objectives a skill item is offered with.</summary>
internal sealed class ObjectiveEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGroup("/api/v1/catalog").WithTags("Catalog: objectives")
            .MapGet("/skill-items/{id:guid}/objectives", async (Guid id,
                IQueryHandler<ListSkillItemObjectivesQuery, IReadOnlyList<SkillItemObjective>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListSkillItemObjectivesQuery(id), ct)))
            .RequirePermission(CatalogPermissions.View).WithName("Catalog.ListSkillItemObjectives");
}
