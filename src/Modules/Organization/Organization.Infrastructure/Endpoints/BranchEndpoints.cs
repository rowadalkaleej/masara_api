using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Identity.Contracts;
using Identity.Contracts.Users;
using Organization.Contracts;
using Organization.Contracts.Branches;
using Organization.Contracts.Files;
using SharedKernel;

namespace Organization.Infrastructure.Endpoints;

/// <summary>Branch management (BR-ORG-002, BR-008, AC-001, AC-009). Branch-level routes are scope checked by the
/// pipeline: a branch the caller cannot reach answers 404.</summary>
internal sealed class BranchEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/organization/branches").WithTags("Organization: branches");

        group.MapGet("/", ListAsync)
            .RequirePermission(OrganizationPermissions.BranchesView)
            .WithName("Organization.ListBranches");

        group.MapGet("/cities", async (IQueryHandler<ListBranchCitiesQuery, IReadOnlyList<string>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new ListBranchCitiesQuery(), ct)))
            .RequirePermission(OrganizationPermissions.BranchesView)
            .WithName("Organization.ListBranchCities");

        group.MapPost("/", async ([FromBody] BranchRequest body, ICommandHandler<CreateBranchCommand, BranchDetails> h, CancellationToken ct) =>
            {
                Result<BranchDetails> result = await h.HandleAsync(new CreateBranchCommand(
                    body.Code ?? string.Empty, body.NameAr ?? string.Empty, body.NameEn ?? string.Empty, body.City ?? string.Empty,
                    body.Email, body.PhoneNumber, body.Address), ct);
                return result.IsSuccess
                    ? TypedResults.Created($"/api/v1/organization/branches/{result.Value!.Id}", result.Value)
                    : result.ToProblem();
            })
            .RequirePermission(OrganizationPermissions.BranchesCreate)
            .WithName("Organization.CreateBranch");

        group.MapGet("/{branchId:guid}", async (Guid branchId, HttpContext http, IQueryHandler<GetBranchQuery, BranchDetails> h, CancellationToken ct) =>
                EndpointResults.OkWithETag(http, await h.HandleAsync(new GetBranchQuery(branchId), ct), b => b.Version))
            .RequireBranchPermission(OrganizationPermissions.BranchesView)
            .WithName("Organization.GetBranch");

        group.MapPut("/{branchId:guid}", async (Guid branchId, HttpContext http, [FromBody] BranchRequest body,
                ICommandHandler<UpdateBranchCommand, BranchDetails> h, CancellationToken ct) =>
                EndpointResults.OkWithETag(http, await h.HandleAsync(new UpdateBranchCommand(
                    branchId, body.NameAr ?? string.Empty, body.NameEn ?? string.Empty, body.City ?? string.Empty,
                    body.Email, body.PhoneNumber, body.Address, IfMatch.Read(http.Request)), ct), b => b.Version))
            .RequireBranchPermission(OrganizationPermissions.BranchesUpdate)
            .WithName("Organization.UpdateBranch");

        group.MapGet("/{branchId:guid}/logo", async (Guid branchId, HttpContext http, IQueryHandler<GetBranchLogoQuery, LogoFile> h, CancellationToken ct) =>
                EndpointResults.Image(http, await h.HandleAsync(new GetBranchLogoQuery(branchId), ct), "private", 300))
            .RequireBranchPermission(OrganizationPermissions.BranchesView)
            .WithName("Organization.GetBranchLogo");

        group.MapPost("/{branchId:guid}/logo", SetLogoAsync)
            .RequireBranchPermission(OrganizationPermissions.BranchesUpdate)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(LogoLimits.MaxBytes + 64 * 1024))
            .WithName("Organization.SetBranchLogo");

        group.MapDelete("/{branchId:guid}/logo", async (Guid branchId, ICommandHandler<RemoveBranchLogoCommand, BranchDetails> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new RemoveBranchLogoCommand(branchId), ct)))
            .RequireBranchPermission(OrganizationPermissions.BranchesUpdate)
            .WithName("Organization.RemoveBranchLogo");

        group.MapPost("/{branchId:guid}/deactivate", async (Guid branchId, ICommandHandler<DeactivateBranchCommand, BranchDetails> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new DeactivateBranchCommand(branchId), ct)))
            .RequirePermission(OrganizationPermissions.BranchesManage)
            .WithName("Organization.DeactivateBranch");

        group.MapPut("/{branchId:guid}/manager", async (Guid branchId, HttpContext http, [FromBody] ManagerRequest body,
                ICommandHandler<SetBranchManagerCommand, BranchDetails> h, CancellationToken ct) =>
                EndpointResults.OkWithETag(http, await h.HandleAsync(
                    new SetBranchManagerCommand(branchId, body.UserId, IfMatch.Read(http.Request)), ct), b => b.Version))
            .RequirePermission(OrganizationPermissions.BranchesManage)
            .WithName("Organization.SetBranchManager");

        group.MapGet("/{branchId:guid}/users", async (Guid branchId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery] int? pageSize,
                [FromQuery] string? sort,
                IQueryHandler<ListBranchUsersQuery, PageResponse<BranchUser>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new ListBranchUsersQuery(branchId, search, page ?? 1, pageSize ?? 20, sort), ct)))
            .RequireBranchPermission(IdentityPermissions.UsersView)
            .WithName("Organization.ListBranchUsers");

        group.MapGet("/{branchId:guid}/history", async (Guid branchId, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListBranchHistoryQuery, PageResponse<AuditEntry>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new ListBranchHistoryQuery(branchId, page ?? 1, pageSize ?? 20), ct)))
            .RequireBranchPermission(AuditPermissions.View)
            .WithName("Organization.ListBranchHistory");

        group.MapPost("/{branchId:guid}/activate", async (Guid branchId, ICommandHandler<ActivateBranchCommand, BranchDetails> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new ActivateBranchCommand(branchId), ct)))
            .RequirePermission(OrganizationPermissions.BranchesManage)
            .WithName("Organization.ActivateBranch");
    }

    internal sealed record ManagerRequest(Guid? UserId);

    internal sealed record BranchRequest(
        string? Code, string? NameAr, string? NameEn, string? City, string? Email, string? PhoneNumber, string? Address);

    private static async Task<IResult> ListAsync(
        [FromQuery] string? search,
        [FromQuery] string? city,
        [FromQuery] string? status,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? sort,
        [FromServices] IQueryHandler<ListBranchesQuery, PageResponse<BranchListItem>> handler,
        CancellationToken ct) =>
        EndpointResults.Ok(await handler.HandleAsync(
            new ListBranchesQuery(search, city, EndpointResults.Status(status), page ?? 1, pageSize ?? 50, sort), ct));

    /// <summary>Multipart form with one file field named <c>file</c>.</summary>
    private static async Task<IResult> SetLogoAsync(
        Guid branchId,
        IFormFile? file,
        [FromServices] ICommandHandler<SetBranchLogoCommand, BranchDetails> handler,
        CancellationToken ct)
    {
        Result<byte[]> content = await EndpointResults.ReadImageAsync(file, ct);
        return content.IsFailure
            ? content.ToProblem()
            : EndpointResults.Ok(await handler.HandleAsync(new SetBranchLogoCommand(branchId, content.Value!), ct));
    }
}
