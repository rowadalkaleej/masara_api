using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Identity.Contracts.Me;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Identity.Infrastructure.Endpoints;

/// <summary>The signed-in user's own data. Any authenticated user (fallback policy).</summary>
internal sealed class MeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/identity/me").WithTags("Identity: me");

        // Authenticated only, on purpose: every signed-in user may read their own profile.
        group.MapGet("/", GetMeAsync).RequireAuthorization().WithName("Identity.GetMe");
    }

    private static async Task<IResult> GetMeAsync(
        [FromServices] IQueryHandler<GetMeQuery, MeResponse> handler,
        CancellationToken ct)
    {
        Result<MeResponse> result = await handler.HandleAsync(new GetMeQuery(), ct);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
    }
}
