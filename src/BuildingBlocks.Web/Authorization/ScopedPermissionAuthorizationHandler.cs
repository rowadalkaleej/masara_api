using BuildingBlocks.Scope;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Web.Authorization;

/// <summary>
/// Route permission check (403): succeeds when the authenticated caller holds the permission in the
/// <b>active scope</b>, as resolved per request by <see cref="IScopeContext"/>. Nothing is read from token
/// claims, so a role change applies on the caller's next request (BR-015). Never calls <c>Fail()</c>, so
/// it never blocks a policy another handler could still satisfy.
/// </summary>
public sealed class ScopedPermissionAuthorizationHandler : AuthorizationHandler<HasPermissionAttribute>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, HasPermissionAttribute requirement)
    {
        if (await ScopedPermissions.GetAsync(context) is { } granted && granted.Contains(requirement.Permission))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>The <see cref="HasAnyPermissionAttribute"/> counterpart of
/// <see cref="ScopedPermissionAuthorizationHandler"/>: at least one of the codes in the active scope.</summary>
public sealed class ScopedAnyPermissionAuthorizationHandler : AuthorizationHandler<HasAnyPermissionAttribute>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, HasAnyPermissionAttribute requirement)
    {
        if (await ScopedPermissions.GetAsync(context) is { } granted && requirement.Permissions.Any(granted.Contains))
        {
            context.Succeed(requirement);
        }
    }
}

internal static class ScopedPermissions
{
    /// <summary>The caller's permissions in the active scope, or <see langword="null"/> when unauthenticated
    /// or outside an HTTP request. The handlers are singletons, so the scoped <see cref="IScopeContext"/> is
    /// resolved from the request's own services.</summary>
    public static async Task<IReadOnlySet<string>?> GetAsync(AuthorizationHandlerContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true || context.Resource is not HttpContext httpContext)
        {
            return null;
        }

        IScopeContext scope = httpContext.RequestServices.GetRequiredService<IScopeContext>();
        return await scope.GetPermissionsAsync(httpContext.RequestAborted);
    }
}
