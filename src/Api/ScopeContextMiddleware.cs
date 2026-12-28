using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Identity.Contracts.Access;
using SharedKernel;
using Students.Contracts;

namespace Api;

/// <summary>
/// Runs after the session check, before authorization. Every signed-in request passes here, so this is where guardians are kept out
/// while the Guardian portal is closed (403 <c>identity.guardian_portal.closed</c>). Then it validates <c>X-Branch-Id</c> (the branch exists in
/// the organization and the caller may work there, an inactive one only with <c>organization.branches.manage</c>)
/// and fixes the request's active branch. Anything else is a 403 <c>identity.scope.branch_not_accessible</c>.
/// A user who must change a temporary password gets 403 <c>identity.auth.password_change_required</c> outside
/// <c>auth/*</c> and <c>GET me</c>. Not for signing out (<see cref="SignOutRequest"/>).
/// </summary>
internal sealed class ScopeContextMiddleware(RequestDelegate next)
{
    public const string BranchHeader = "X-Branch-Id";

    private static readonly Error BranchNotAccessible =
        Error.Forbidden("identity.scope.branch_not_accessible", "You cannot work in this branch.");

    private static readonly Error PasswordChangeRequired =
        Error.Forbidden("identity.auth.password_change_required", "Change your password to continue.");

    public async Task InvokeAsync(HttpContext context, IScopeContextInitializer scope)
    {
        if (context.User.Identity?.IsAuthenticated == true && !SignOutRequest.Is(context.Request))
        {
            Guid? branchId = null;
            string header = context.Request.Headers[BranchHeader].ToString();
            if (!string.IsNullOrWhiteSpace(header))
            {
                if (!Guid.TryParse(header, out Guid parsed))
                {
                    await Result.Failure(BranchNotAccessible).ToProblem().ExecuteAsync(context);
                    return;
                }

                branchId = parsed;
            }

            Result initialized = await scope.InitializeAsync(branchId, IsOfGuardianPortal(context), context.RequestAborted);
            if (initialized.IsFailure)
            {
                await initialized.ToProblem().ExecuteAsync(context);
                return;
            }

            if (scope.MustChangePassword && !AllowedBeforePasswordChange(context.Request))
            {
                await Result.Failure(PasswordChangeRequired).ToProblem().ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    }

    // In the routes that both portals share, the module goes by who takes part.
    private static bool IsOfGuardianPortal(HttpContext context) =>
        context.GetEndpoint() is RouteEndpoint route
        && GuardianRoutes.Includes(route.RoutePattern.RawText, route.Metadata.GetOrderedMetadata<HasPermissionAttribute>().Select(p => p.Permission));

    // A user holding a temporary password may only sign out, change it, and read who they are.
    private static bool AllowedBeforePasswordChange(HttpRequest request) =>
        request.Path.StartsWithSegments("/api/v1/identity/auth", StringComparison.OrdinalIgnoreCase)
        || HttpMethods.IsGet(request.Method)
            && request.Path.Equals("/api/v1/identity/me", StringComparison.OrdinalIgnoreCase);
}
