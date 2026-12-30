using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Identity.Contracts;
using Identity.Contracts.Audit;
using Identity.Contracts.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Identity.Infrastructure.Endpoints;

/// <summary>User administration (BR-IAM-001, BR-IAM-006, BR-007): list, create, view, update, activate,
/// deactivate, invitations, sessions and history. Every route is scope-filtered in its handler.</summary>
internal sealed class UserEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder users = app.MapGroup("/api/v1/identity/users").WithTags("Identity: users");

        users.MapGet("/", ListAsync).RequireAnyPermission(IdentityPermissions.UsersView, IdentityPermissions.SupervisorsAppoint).WithName("Identity.ListUsers");

        users.MapGet("/names", async ([FromQuery] Guid[]? ids, IQueryHandler<NameUsersQuery, UserNames> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new NameUsersQuery(ids ?? []), ct)))
            .RequireAnyPermission(IdentityPermissions.UsersView, IdentityPermissions.SupervisorsAppoint).WithName("Identity.NameUsers");

        users.MapGet("/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetUserQuery, UserDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new GetUserQuery(id), ct)))
            .RequirePermission(IdentityPermissions.UsersView).WithName("Identity.GetUser");

        users.MapPost("/", async ([FromBody] CreateUserRequest body, HttpContext http, ICommandHandler<CreateUserCommand, CreatedUser> h, CancellationToken ct) =>
            {
                Result<CreatedUser> result = await h.HandleAsync(
                    new CreateUserCommand(body.FullName ?? string.Empty, body.Email ?? string.Empty, body.PhoneNumber,
                        body.PreferredLanguage, body.Assignments ?? [], body.SendInvitation ?? true, body.Profile), ct);
                if (result.IsFailure)
                {
                    return EndpointResults.Ok(result);
                }

                // The temporary password, when there is one, is shown once: keep it out of every cache.
                http.Response.Headers.CacheControl = "no-store";
                IfMatch.WriteETag(http.Response, result.Value!.User.Version);
                return TypedResults.Created($"/api/v1/identity/users/{result.Value.User.Id}", result.Value);
            })
            .RequirePermission(IdentityPermissions.UsersCreate).WithName("Identity.CreateUser");

        users.MapPut("/{id:guid}", async (Guid id, [FromBody] UpdateUserRequest body, HttpContext http, ICommandHandler<UpdateUserCommand, UserDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(
                    new UpdateUserCommand(id, body.FullName ?? string.Empty, body.Email ?? string.Empty, body.PhoneNumber,
                        body.PreferredLanguage, IfMatch.Read(http.Request), body.Profile), ct)))
            .RequirePermission(IdentityPermissions.UsersUpdate).WithName("Identity.UpdateUser");

        users.MapPost("/{id:guid}/deactivate", async (Guid id, ICommandHandler<DeactivateUserCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new DeactivateUserCommand(id), ct)))
            .RequirePermission(IdentityPermissions.UsersActivate).WithName("Identity.DeactivateUser");

        users.MapPost("/{id:guid}/activate", async (Guid id, ICommandHandler<ActivateUserCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new ActivateUserCommand(id), ct)))
            .RequirePermission(IdentityPermissions.UsersActivate).WithName("Identity.ActivateUser");

        users.MapPost("/{id:guid}/resend-invitation", async (Guid id, ICommandHandler<ResendInvitationCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new ResendInvitationCommand(id), ct)))
            .RequirePermission(IdentityPermissions.UsersUpdate).WithName("Identity.ResendInvitation");

        users.MapPost("/{id:guid}/reset-password", async (Guid id, [FromBody] AdminResetRequest? body, HttpContext http, ICommandHandler<ResetUserPasswordCommand, AdminPasswordReset> h, CancellationToken ct) =>
            {
                Result<AdminPasswordReset> result = await h.HandleAsync(new ResetUserPasswordCommand(id, body?.SendLink ?? true), ct);
                http.Response.Headers.CacheControl = "no-store";
                return EndpointResults.Ok(result);
            })
            .RequirePermission(IdentityPermissions.UsersResetPassword).WithName("Identity.ResetUserPassword");

        users.MapGet("/{id:guid}/sessions", async (Guid id, IQueryHandler<ListUserSessionsQuery, IReadOnlyList<SessionItem>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new ListUserSessionsQuery(id), ct)))
            .RequirePermission(IdentityPermissions.SessionsManage).WithName("Identity.ListUserSessions");

        users.MapDelete("/{id:guid}/sessions/{sessionId:guid}", async (Guid id, Guid sessionId, ICommandHandler<RevokeUserSessionCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new RevokeUserSessionCommand(id, sessionId), ct)))
            .RequirePermission(IdentityPermissions.SessionsManage).WithName("Identity.RevokeUserSession");

        users.MapPost("/{id:guid}/revoke-access", async (Guid id, ICommandHandler<RevokeUserAccessCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new RevokeUserAccessCommand(id), ct)))
            .RequirePermission(IdentityPermissions.SessionsManage).WithName("Identity.RevokeUserAccess");

        users.MapGet("/{id:guid}/history", async (Guid id, [FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<GetUserHistoryQuery, PageResponse<AuditEntry>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new GetUserHistoryQuery(id, page ?? 1, pageSize ?? 20), ct)))
            .RequirePermission(IdentityPermissions.UsersView).WithName("Identity.GetUserHistory");
    }

    internal sealed record CreateUserRequest(
        string? FullName,
        string? Email,
        string? PhoneNumber,
        string? PreferredLanguage,
        IReadOnlyList<InitialAssignment>? Assignments,
        bool? SendInvitation,
        UserProfileFields? Profile);

    internal sealed record AdminResetRequest(bool? SendLink);

    internal sealed record UpdateUserRequest(string? FullName, string? Email, string? PhoneNumber, string? PreferredLanguage, UserProfileFields? Profile);

    private static async Task<IResult> ListAsync(
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] Guid? roleId,
        [FromQuery] Guid? branchId,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? sort,
        [FromServices] IQueryHandler<ListUsersQuery, PageResponse<UserListItem>> handler,
        CancellationToken ct) =>
        EndpointResults.Ok(await handler.HandleAsync(
            new ListUsersQuery(search, EndpointResults.Status(status), roleId, branchId, page ?? 1, pageSize ?? 20, sort), ct));

    private static IResult WithETag(HttpContext http, Result<UserDetails> result)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, result.Value!.Version);
        }

        return EndpointResults.Ok(result);
    }
}
