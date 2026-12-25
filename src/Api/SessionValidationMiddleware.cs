using System.IdentityModel.Tokens.Jwt;
using BuildingBlocks.Web.Results;
using Identity.Contracts.Sessions;
using SharedKernel;

namespace Api;

/// <summary>
/// Runs after JWT validation: a token is only honored while its session is live (not signed out, revoked
/// or expired), its user is active and the user's security stamp is unchanged. A signed-out token is
/// therefore refused on the next request, not when it expires. Any failure is a 401
/// <c>auth.session_expired</c>. Not for signing out (<see cref="SignOutRequest"/>).
/// </summary>
internal sealed class SessionValidationMiddleware(RequestDelegate next)
{
    private static readonly Error SessionEnded =
        Error.Unauthorized("auth.session_expired", "The session has ended. Sign in again.");

    public async Task InvokeAsync(HttpContext context, IUserSessionState sessions)
    {
        if (context.User.Identity?.IsAuthenticated == true && !SignOutRequest.Is(context.Request))
        {
            bool valid =
                Guid.TryParse(context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out Guid userId)
                && Guid.TryParse(context.User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value, out Guid sessionId)
                && await sessions.IsValidAsync(userId, sessionId, context.RequestAborted);

            if (!valid)
            {
                await Result.Failure(SessionEnded).ToProblem().ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    }
}
