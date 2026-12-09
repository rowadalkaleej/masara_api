using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Organization.Contracts;
using Organization.Contracts.Branches;

namespace Organization.Infrastructure.Endpoints;

/// <summary>The organization administrator's landing page: every branch at a glance.</summary>
internal sealed class OverviewEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/organization/overview", async (IQueryHandler<GetOrganizationOverviewQuery, OrganizationOverview> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new GetOrganizationOverviewQuery(), ct)))
            .WithTags("Organization: overview")
            .RequirePermission(OrganizationPermissions.BranchesView)
            .WithName("Organization.GetOverview");
}
