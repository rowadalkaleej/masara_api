using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Organization.Contracts;
using Organization.Contracts.Branches;
using SharedKernel;

namespace Organization.Infrastructure.Endpoints;

/// <summary>Read-only branch list (O0) so the web can show branches and the branch switcher.</summary>
internal sealed class BranchEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/organization/branches").WithTags("Organization: branches");

        group.MapGet("/", ListAsync)
            .RequirePermission(OrganizationPermissions.BranchesView)
            .WithName("Organization.ListBranches");
    }

    private static async Task<IResult> ListAsync(
        [FromQuery] string? search,
        [FromQuery] string? city,
        [FromQuery] string? status,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromServices] IQueryHandler<ListBranchesQuery, PageResponse<BranchListItem>> handler,
        CancellationToken ct)
    {
        bool? isActive = status?.ToLowerInvariant() switch
        {
            "active" => true,
            "inactive" => false,
            _ => null,
        };
        Result<PageResponse<BranchListItem>> result =
            await handler.HandleAsync(new ListBranchesQuery(search, city, isActive, page ?? 1, pageSize ?? 50), ct);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
    }
}
