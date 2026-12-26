using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The IEPs of a student. A sign-in only on the route: the handlers answer 404 to anyone who does not read the IEPs of
/// the student. No route makes an IEP: the approval of a diagnosis does.</summary>
internal sealed class IndividualPlanEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/iep/students/{studentId:guid}/ieps",
                async (Guid studentId, IQueryHandler<ListStudentIepsQuery, IReadOnlyList<IepSummary>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListStudentIepsQuery(studentId), ct)))
            .WithTags("Iep: IEPs").RequireAuthorization().WithName("Iep.ListStudentIeps");

        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: IEPs").RequireAuthorization();

        g.MapGet("/", async (Guid id, HttpContext http, IQueryHandler<GetIepQuery, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetIepQuery(id), ct), i => i.Version))
            .WithName("Iep.GetIep");

        g.MapGet("/history", async (Guid id, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<GetIepHistoryQuery, PageResponse<IepHistoryItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepHistoryQuery(id, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Iep.GetIepHistory");
    }
}
