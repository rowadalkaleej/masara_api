using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>What waits for the caller. A sign-in only on the routes: the handlers go by the staff roles that they hold and by the care teams they are on.</summary>
internal sealed class AttentionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/attention-list").WithTags("Iep: Attention list").RequireAuthorization();

        g.MapGet("/", async ([FromQuery] Guid? branchId, IQueryHandler<GetAttentionListQuery, AttentionList> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetAttentionListQuery(branchId), ct)))
            .WithName("Iep.GetAttentionList");

        g.MapGet("/mine", async (IQueryHandler<GetMyAttentionListQuery, AttentionList> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetMyAttentionListQuery(), ct)))
            .WithName("Iep.GetMyAttentionList");
    }
}
