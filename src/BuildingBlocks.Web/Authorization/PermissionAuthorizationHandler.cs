using BuildingBlocks;
using Microsoft.AspNetCore.Authorization;

namespace BuildingBlocks.Web.Authorization;

/// <summary>
/// Succeeds iff the caller is authenticated and carries a matching permission claim. Never calls
/// <c>Fail()</c>, so it never blocks a policy another handler could still satisfy. Registered once by the
/// host as a singleton <c>IAuthorizationHandler</c>.
/// </summary>
public sealed class PermissionAuthorizationHandler : AuthorizationHandler<HasPermissionAttribute>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, HasPermissionAttribute requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && context.User.HasClaim(PermissionClaim.Type, requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
