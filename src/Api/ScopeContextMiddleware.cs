using BuildingBlocks.Web.Results;
using Identity.Contracts.Access;
using SharedKernel;

namespace Api;

/// <summary>
/// Runs after the session check, before authorization: validates <c>X-Branch-Id</c> (the branch exists in
/// the company and the caller may work there, an inactive one only with <c>organization.branches.manage</c>)
/// and fixes the request's active branch. Anything else is a 403 <c>identity.scope.branch_not_accessible</c>.
/// </summary>
internal sealed class ScopeContextMiddleware(RequestDelegate next)
{
    public const string BranchHeader = "X-Branch-Id";

    private static readonly Error BranchNotAccessible =
        Error.Forbidden("identity.scope.branch_not_accessible", "You cannot work in this branch.");

    public async Task InvokeAsync(HttpContext context, IScopeContextInitializer scope)
    {
        if (context.User.Identity?.IsAuthenticated == true)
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

            Result initialized = await scope.InitializeAsync(branchId, context.RequestAborted);
            if (initialized.IsFailure)
            {
                await initialized.ToProblem().ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    }
}
