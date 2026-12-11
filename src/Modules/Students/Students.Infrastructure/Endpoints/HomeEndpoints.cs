using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Students.Contracts.Home;

namespace Students.Infrastructure.Endpoints;

/// <summary>The Students part of the signed-in user's home (role dashboards A2). Any signed-in user: the handler
/// returns only what the caller's permissions reach, and empty parts otherwise.</summary>
internal sealed class HomeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/students/home", async (IQueryHandler<GetStudentsHomeQuery, StudentsHome> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetStudentsHomeQuery(), ct)))
            .WithTags("Students: home")
            .RequireAuthorization()
            .WithName("Students.Home");
}
