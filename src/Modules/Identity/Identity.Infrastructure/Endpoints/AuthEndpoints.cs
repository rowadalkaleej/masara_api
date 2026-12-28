using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Identity.Contracts.Auth;
using Identity.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Identity.Infrastructure.Endpoints;

/// <summary><c>POST auth/login</c>, <c>auth/refresh</c>, <c>auth/logout</c>, <c>auth/forgot-password</c>,
/// <c>auth/reset-password</c> and <c>auth/change-password</c> (BR-IAM-002).</summary>
internal sealed class AuthEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/identity/auth").WithTags("Identity: auth");

        group.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthLogin)
            .WithName("Identity.Login");

        group.MapPost("/login/phone", LoginWithPhoneAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthLogin)
            .WithName("Identity.LoginWithPhone");

        // Students plan G5: a one-time SMS code instead of the password (parents).
        group.MapPost("/login/phone/code", async ([FromBody] PhoneCodeRequest request, [FromServices] ICommandHandler<RequestSignInCodeCommand> handler,
                CancellationToken ct) =>
            {
                Result result = await handler.HandleAsync(new RequestSignInCodeCommand(request.Phone ?? string.Empty), ct);
                return result.IsSuccess ? TypedResults.Accepted((string?)null) : result.ToProblem();
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthLogin)
            .WithName("Identity.RequestSignInCode");

        group.MapPost("/login/phone/verify", async ([FromBody] PhoneCodeRequest request, HttpContext http,
                [FromServices] ICommandHandler<LoginWithPhoneCodeCommand, IssuedSession> handler, CancellationToken ct) =>
                Respond(http, await handler.HandleAsync(new LoginWithPhoneCodeCommand(request.Phone ?? string.Empty, request.Code ?? string.Empty, Client(http)), ct)))
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthLogin)
            .WithName("Identity.LoginWithPhoneCode");

        group.MapPost("/refresh", RefreshAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthRefresh)
            .WithName("Identity.Refresh");

        // Anonymous, so that an expired access token does not keep the session alive: the cookie is enough.
        group.MapPost("/logout", LogoutAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthRefresh)
            .WithName("Identity.Logout");

        // Invitation and reset links: anonymous, and as strictly limited as sign-in.
        group.MapPost("/reset-password", ResetPasswordAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthLogin)
            .WithName("Identity.ResetPassword");

        // Always 202, known address or not.
        group.MapPost("/forgot-password", ForgotPasswordAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthLogin)
            .WithName("Identity.ForgotPassword");

        group.MapPost("/change-password", ChangePasswordAsync)
            .RequireAuthorization()
            .RequireRateLimiting(RateLimitPolicies.AuthSession)
            .WithName("Identity.ChangePassword");
    }

    internal sealed record ForgotPasswordRequest(string? Email);

    private static async Task<IResult> ForgotPasswordAsync(
        [FromBody] ForgotPasswordRequest request,
        HttpContext http,
        [FromServices] ICommandHandler<ForgotPasswordCommand> handler,
        CancellationToken ct)
    {
        Result result = await handler.HandleAsync(new ForgotPasswordCommand(request.Email ?? string.Empty, Client(http)), ct);
        return result.IsSuccess ? TypedResults.Accepted((string?)null) : result.ToProblem();
    }

    internal sealed record ResetPasswordRequest(string? Token, string? NewPassword);

    internal sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

    private static async Task<IResult> ResetPasswordAsync(
        [FromBody] ResetPasswordRequest request,
        HttpContext http,
        [FromServices] ICommandHandler<ResetPasswordCommand> handler,
        CancellationToken ct)
    {
        Result result = await handler.HandleAsync(
            new ResetPasswordCommand(request.Token ?? string.Empty, request.NewPassword ?? string.Empty, Client(http)), ct);
        return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
    }

    private static async Task<IResult> ChangePasswordAsync(
        [FromBody] ChangePasswordRequest request,
        HttpContext http,
        [FromServices] ICommandHandler<ChangePasswordCommand> handler,
        CancellationToken ct)
    {
        Result result = await handler.HandleAsync(
            new ChangePasswordCommand(request.CurrentPassword ?? string.Empty, request.NewPassword ?? string.Empty, Client(http)), ct);
        return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
    }

    internal sealed record LoginRequest(string? Email, string? Password);

    internal sealed record PhoneLoginRequest(string? Phone, string? Password);

    internal sealed record PhoneCodeRequest(string? Phone, string? Code);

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

    private static async Task<IResult> LoginWithPhoneAsync(
        [FromBody] PhoneLoginRequest request,
        HttpContext http,
        [FromServices] ICommandHandler<LoginWithPhoneCommand, IssuedSession> handler,
        CancellationToken ct)
    {
        Result<IssuedSession> result = await handler.HandleAsync(
            new LoginWithPhoneCommand(request.Phone ?? string.Empty, request.Password ?? string.Empty, Client(http)), ct);
        return Respond(http, result);
    }

    /// <param name="IdleSeconds">How long ago the user last did something, in any tab. Only this moves the idle limit.</param>
    internal sealed record RefreshRequest(int? IdleSeconds);

    /// <summary>Refusals of a refresh that leave the session as it is. The browser keeps the cookie: to go on later, and to sign out until then.</summary>
    private static readonly Error[] KeepTheSession = [IdentityErrors.GuardianPortalClosed, IdentityErrors.GuardianAccessPaused];

    private static async Task<IResult> RefreshAsync(
        [FromBody] RefreshRequest? request,
        HttpContext http,
        [FromServices] ICommandHandler<RefreshCommand, IssuedSession> handler,
        CancellationToken ct)
    {
        Result<IssuedSession> result = await handler.HandleAsync(
            new RefreshCommand(RefreshCookie.Read(http.Request) ?? string.Empty, Client(http), IdleFor(request)), ct);
        if (result.IsFailure && !KeepTheSession.Contains(result.Error))
        {
            RefreshCookie.Clear(http.Response);
        }

        return Respond(http, result);
    }

    private static TimeSpan? IdleFor(RefreshRequest? request) =>
        request?.IdleSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null;

    private static async Task<IResult> LogoutAsync(
        HttpContext http,
        [FromServices] ICommandHandler<LogoutCommand> handler,
        CancellationToken ct)
    {
        Result result = await handler.HandleAsync(new LogoutCommand(RefreshCookie.Read(http.Request), Client(http)), ct);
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
