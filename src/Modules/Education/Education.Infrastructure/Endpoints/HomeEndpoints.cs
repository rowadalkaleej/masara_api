using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Education.Contracts.Home;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Education.Infrastructure.Endpoints;

/// <summary>The Education part of the signed-in user's home (role dashboards A3). Any signed-in user; counts only
/// where the caller holds the matching permission.</summary>
internal sealed class HomeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/education/home", async (IQueryHandler<GetEducationHomeQuery, EducationHome> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetEducationHomeQuery(), ct)))
            .WithTags("Education: home")
            .RequireAuthorization()
            .WithName("Education.Home");
}
