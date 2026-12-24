using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Identity.Contracts;
using Identity.Contracts.Access;
using Identity.Contracts.Audit;
using Identity.Contracts.Roles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Identity.Infrastructure.Endpoints;

/// <summary>Roles and the permission catalog (BR-IAM-003, BR-IAM-004).</summary>
internal sealed class RoleEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/identity").WithTags("Identity: roles");

        group.MapGet("/permissions", (IQueryHandler<GetPermissionCatalogQuery, PermissionCatalogResponse> h, CancellationToken ct) =>
                Run(h.HandleAsync(new GetPermissionCatalogQuery(), ct)))
            .RequirePermission(IdentityPermissions.RolesView).WithName("Identity.GetPermissionCatalog");

        group.MapGet("/roles", ListAsync).RequireAnyPermission(IdentityPermissions.RolesView, IdentityPermissions.SupervisorsAppoint).WithName("Identity.ListRoles");

        group.MapGet("/roles/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetRoleQuery, RoleDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new GetRoleQuery(id), ct)))
            .RequireAnyPermission(IdentityPermissions.RolesView, IdentityPermissions.SupervisorsAppoint).WithName("Identity.GetRole");

        group.MapPost("/roles", async ([FromBody] RoleRequest body, HttpContext http, ICommandHandler<CreateRoleCommand, RoleDetails> h, CancellationToken ct) =>
            {
                Result<RoleDetails> result = await h.HandleAsync(
                    new CreateRoleCommand(body.NameAr ?? string.Empty, body.NameEn ?? string.Empty, body.Description,
                        body.Level ?? AccessLevel.Branch, body.Permissions ?? []), ct);
                return result.IsSuccess
                    ? TypedResults.Created($"/api/v1/identity/roles/{result.Value!.Id}", result.Value)
                    : EndpointResults.Ok(result);
            })
            .RequirePermission(IdentityPermissions.RolesManage).WithName("Identity.CreateRole");

        group.MapPut("/roles/{id:guid}", async (Guid id, [FromBody] RoleRequest body, HttpContext http, ICommandHandler<UpdateRoleCommand, RoleDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(
                    new UpdateRoleCommand(id, body.NameAr ?? string.Empty, body.NameEn ?? string.Empty, body.Description, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(IdentityPermissions.RolesManage).WithName("Identity.UpdateRole");

        group.MapPut("/roles/{id:guid}/permissions", async (Guid id, [FromBody] PermissionsRequest body, HttpContext http, ICommandHandler<ReplaceRolePermissionsCommand, RoleDetails> h, CancellationToken ct) =>
                WithETag(http, await h.HandleAsync(new ReplaceRolePermissionsCommand(id, body.Permissions ?? [], IfMatch.Read(http.Request)), ct)))
            .RequirePermission(IdentityPermissions.RolesManage).WithName("Identity.ReplaceRolePermissions");

        group.MapPost("/roles/{id:guid}/deactivate", async (Guid id, ICommandHandler<DeactivateRoleCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new DeactivateRoleCommand(id), ct)))
            .RequirePermission(IdentityPermissions.RolesManage).WithName("Identity.DeactivateRole");

        group.MapPost("/roles/{id:guid}/activate", async (Guid id, ICommandHandler<ActivateRoleCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new ActivateRoleCommand(id), ct)))
            .RequirePermission(IdentityPermissions.RolesManage).WithName("Identity.ActivateRole");

        group.MapGet("/roles/{id:guid}/history", async (Guid id, [FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<GetRoleHistoryQuery, PageResponse<AuditEntry>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new GetRoleHistoryQuery(id, page ?? 1, pageSize ?? 20), ct)))
            .RequirePermission(IdentityPermissions.RolesView).WithName("Identity.GetRoleHistory");
    }

    internal sealed record RoleRequest(string? NameAr, string? NameEn, string? Description, AccessLevel? Level, IReadOnlyList<string>? Permissions);

    internal sealed record PermissionsRequest(IReadOnlyList<string>? Permissions);

    private static async Task<IResult> ListAsync(
        [FromQuery] string? search,
        [FromQuery] AccessLevel? level,
        [FromQuery] string? status,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? sort,
        [FromServices] IQueryHandler<ListRolesQuery, PageResponse<RoleListItem>> handler,
        CancellationToken ct) =>
        EndpointResults.Ok(await handler.HandleAsync(
            new ListRolesQuery(search, level, EndpointResults.Status(status), page ?? 1, pageSize ?? 20, sort), ct));

    private static async Task<IResult> Run<T>(Task<Result<T>> pending) => EndpointResults.Ok(await pending);

    private static IResult WithETag(HttpContext http, Result<RoleDetails> result)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, result.Value!.Version);
        }

        return EndpointResults.Ok(result);
    }
}
