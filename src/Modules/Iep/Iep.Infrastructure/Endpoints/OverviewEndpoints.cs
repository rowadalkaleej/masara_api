using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Iep.Contracts.Reports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The branch overview and the numbers of the home pages. A sign-in only on the routes, as for the attention list: the handlers go by the staff
/// roles.</summary>
internal sealed class OverviewEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/overview").WithTags("Iep: Branch overview").RequireAuthorization();

        g.MapGet("/", async ([FromQuery] Guid? branchId, [FromQuery] string? kind, IQueryHandler<GetBranchOverviewQuery, BranchOverview> h,
                CancellationToken ct) => R.Ok(await h.HandleAsync(new GetBranchOverviewQuery(branchId, kind), ct)))
            .WithName("Iep.GetBranchOverview");

        g.MapGet("/nothing-waits", async ([FromQuery] Guid? branchId, [FromQuery] int? page, [FromQuery] int? pageSize,
                [FromQuery] string? sort, IQueryHandler<ListNothingWaitsQuery, PageResponse<IepStudent>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListNothingWaitsQuery(branchId, page ?? 1, pageSize ?? 20, sort), ct)))
            .WithName("Iep.ListNothingWaits");

        g.MapGet("/branches", async (IQueryHandler<ListOverviewBranchesQuery, IReadOnlyList<OverviewBranchLine>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListOverviewBranchesQuery(), ct)))
            .WithName("Iep.ListOverviewBranches");

        g.MapGet("/search", async ([FromQuery] string? search, [FromQuery] string? sort, IQueryHandler<SearchOverviewQuery, OverviewSearch> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SearchOverviewQuery(search, sort), ct)))
            .WithName("Iep.SearchOverview");

        g.MapGet("/students/{studentId:guid}", async (Guid studentId, IQueryHandler<GetOverviewStudentQuery, OverviewStudent> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetOverviewStudentQuery(studentId), ct)))
            .WithName("Iep.GetOverviewStudent");

        g.MapGet("/reports-of-who-left", async (IQueryHandler<ListReportsOfWhoLeftQuery, IReadOnlyList<ReportToPublish>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListReportsOfWhoLeftQuery(), ct)))
            .WithName("Iep.ListReportsOfWhoLeft");
    }
}
