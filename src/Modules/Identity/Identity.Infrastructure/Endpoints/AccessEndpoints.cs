using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Identity.Contracts;
using Identity.Contracts.Access;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Identity.Infrastructure.Endpoints;

/// <summary>Scoped role assignments (BR-IAM-005) and the caller's own branches and permissions (AC-007).</summary>
internal sealed class AccessEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder me = app.MapGroup("/api/v1/identity/me").WithTags("Identity: me");
        me.MapGet("/branches", async (string? portal, IQueryHandler<GetMyBranchesQuery, IReadOnlyList<MyBranch>> h, CancellationToken ct) =>
                TryParsePortal(portal, out Portal? asked)
                    ? EndpointResults.Ok(await h.HandleAsync(new GetMyBranchesQuery(asked), ct))
                    : UnknownPortal())
            .RequireAuthorization().WithName("Identity.GetMyBranches");
        me.MapGet("/permissions", async (string? portal, IQueryHandler<GetMyPermissionsQuery, MyPermissions> h, CancellationToken ct) =>
                TryParsePortal(portal, out Portal? asked)
                    ? EndpointResults.Ok(await h.HandleAsync(new GetMyPermissionsQuery(asked), ct))
                    : UnknownPortal())
            .RequireAuthorization().WithName("Identity.GetMyPermissions");
        me.MapGet("/special-education-scope", async (IQueryHandler<GetMySpecialEducationScopeQuery, MySpecialEducationScope> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new GetMySpecialEducationScopeQuery(), ct)))
            .RequireAuthorization().WithName("Identity.GetMySpecialEducationScope");

        RouteGroupBuilder users = app.MapGroup("/api/v1/identity/users").WithTags("Identity: access");
        users.MapGet("/{id:guid}/access", async (Guid id, IQueryHandler<GetUserAccessQuery, UserAccess> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new GetUserAccessQuery(id), ct)))
            .RequireAnyPermission(IdentityPermissions.UsersView, IdentityPermissions.SupervisorsAppoint).WithName("Identity.GetUserAccess");

        // Route check: the caller holds identity.access.assign somewhere in the active scope, or appoints supervisors;
        // the handler then checks the one the role asks for at the exact scope of the assignment.
        users.MapPost("/{id:guid}/access", async (Guid id, [FromBody] AssignRequest body, ICommandHandler<AssignRoleCommand, GivenRole> h, CancellationToken ct) =>
            {
                Result<GivenRole> result = await h.HandleAsync(new AssignRoleCommand(id, body.RoleId, body.BranchId), ct);
                return result.IsSuccess
                    ? TypedResults.Created(
                        $"/api/v1/identity/users/{id}/{(result.Value!.IsWaiting ? "supervisor-appointments" : "access")}/{result.Value.Id}", result.Value)
                    : EndpointResults.Ok(result);
            })
            .RequireAnyPermission(IdentityPermissions.AccessAssign, IdentityPermissions.SupervisorsAppoint).WithName("Identity.AssignRole");

        users.MapDelete("/{id:guid}/access/{assignmentId:guid}", async (Guid id, Guid assignmentId, ICommandHandler<UnassignRoleCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new UnassignRoleCommand(id, assignmentId), ct)))
            .RequireAnyPermission(IdentityPermissions.AccessAssign, IdentityPermissions.SupervisorsAppoint).WithName("Identity.UnassignRole");
    }

    /// <summary>The optional portal, by name in any case. Numbers and lists, which enum parsing takes, are unknown.</summary>
    private static bool TryParsePortal(string? text, out Portal? portal)
    {
        portal = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        portal = Enum.GetValues<Portal>().Cast<Portal?>()
            .FirstOrDefault(p => string.Equals(p.ToString(), text, StringComparison.OrdinalIgnoreCase));
        return portal is not null;
    }

    private static IResult UnknownPortal() =>
        Result.Failure(new ValidationError([new FieldError("portal", "validation.invalid", "Unknown value.")])).ToProblem();

    internal sealed record AssignRequest(Guid RoleId, Guid? BranchId);
}
