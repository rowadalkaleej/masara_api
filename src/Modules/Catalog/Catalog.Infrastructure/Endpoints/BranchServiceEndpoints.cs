using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Catalog.Contracts;
using Catalog.Contracts.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Catalog.Infrastructure.Endpoints;

/// <summary>Branch specialized services (BR-SEC-015). Branch routes are scope checked: another branch answers 404.</summary>
internal sealed class BranchServiceEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/catalog").WithTags("Catalog: branch services");

        g.MapGet("/branches/{branchId:guid}/services", async (Guid branchId, [FromQuery] string? kind,
                IQueryHandler<ListBranchServicesQuery, IReadOnlyList<BranchServiceItem>> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new ListBranchServicesQuery(branchId, kind), ct)))
            .RequireBranchPermission(CatalogPermissions.BranchServicesView).WithName("Catalog.ListBranchServices");

        g.MapPut("/branches/{branchId:guid}/services", async (Guid branchId, [FromBody] BranchServiceInput body,
                ICommandHandler<SetBranchServiceCommand, BranchServiceItem> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new SetBranchServiceCommand(branchId, body), ct)))
            .RequireBranchPermission(CatalogPermissions.BranchServicesManage).WithName("Catalog.SetBranchService");

        g.MapGet("/branch-services/matrix", async ([FromQuery] string? kind, IQueryHandler<GetBranchServicesMatrixQuery, ServiceMatrix> h, CancellationToken ct) =>
                Ok(await h.HandleAsync(new GetBranchServicesMatrixQuery(kind ?? "AssessmentType"), ct)))
            .RequirePermission(CatalogPermissions.BranchServicesView).WithName("Catalog.GetBranchServicesMatrix");
    }

    private static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}
