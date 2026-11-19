using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Identity.Contracts.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Identity.Infrastructure.Endpoints;

/// <summary><c>POST auth/login</c>, <c>auth/refresh</c>, <c>auth/logout</c> (BR-IAM-002).</summary>
internal sealed class AuthEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/identity/auth").WithTags("Identity: auth");

        group.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthLogin)
            .WithName("Identity.Login");

        group.MapPost("/refresh", RefreshAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthRefresh)
            .WithName("Identity.Refresh");

        group.MapPost("/logout", LogoutAsync)
            .RequireRateLimiting(RateLimitPolicies.AuthSession)
            .WithName("Identity.Logout");
    }

    internal sealed record LoginRequest(string? Email, string? Password);

    private static async Task<IResult> LoginAsync(
        [FromBody] LoginRequest request,
        HttpContext http,
        [FromServices] ICommandHandler<LoginCommand, IssuedSession> handler,
        CancellationToken ct)
    {
        Result<IssuedSession> result = await handler.HandleAsync(
            new LoginCommand(request.Email ?? string.Empty, request.Password ?? string.Empty, Client(http)), ct);
        return Respond(http, result);
    }

    private static async Task<IResult> RefreshAsync(
        HttpContext http,
        [FromServices] ICommandHandler<RefreshCommand, IssuedSession> handler,
        CancellationToken ct)
    {
        Result<IssuedSession> result = await handler.HandleAsync(
            new RefreshCommand(RefreshCookie.Read(http.Request) ?? string.Empty, Client(http)), ct);
        if (result.IsFailure)
        {
            RefreshCookie.Clear(http.Response);
        }

        return Respond(http, result);
    }

    private static async Task<IResult> LogoutAsync(
        HttpContext http,
        [FromServices] ICommandHandler<LogoutCommand> handler,
        CancellationToken ct)
    {
        Result result = await handler.HandleAsync(new LogoutCommand(Client(http)), ct);
        RefreshCookie.Clear(http.Response);
        return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
    }

    private static IResult Respond(HttpContext http, Result<IssuedSession> result)
    {
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        IssuedSession issued = result.Value!;
        RefreshCookie.Write(http.Response, issued.RefreshToken, issued.RefreshTokenExpiresAt);
        http.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(issued.ToResponse());
    }

    internal static ClientInfo Client(HttpContext http) => new(
        http.Connection.RemoteIpAddress?.ToString(),
        http.Request.Headers.UserAgent.ToString() is { Length: > 0 } agent ? agent : null);
}
