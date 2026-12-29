using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>What a guardian reads of the IEPs of their child, apart from the routes of the IEP, which answer them 404. A sign-in only on the
/// route: the handler answers 404 to anyone who is not the child's guardian. Nothing here is written but who opened a file.</summary>
internal sealed class GuardianIepEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/my-children/{studentId:guid}/ieps").WithTags("Iep: guardian's view").RequireAuthorization();

        g.MapGet("/", async (Guid studentId, [FromQuery] Guid? termId, IQueryHandler<GetGuardianIepQuery, GuardianIepPage> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetGuardianIepQuery(studentId, termId), ct)))
            .WithName("Iep.GetGuardianIep");

        g.MapGet("/{iepId:guid}/sessions", async (Guid studentId, Guid iepId, [FromQuery] Guid? termId, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListGuardianSessionsQuery, PageResponse<GuardianSession>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGuardianSessionsQuery(studentId, iepId, termId, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Iep.ListGuardianSessions");

        g.MapGet("/{iepId:guid}/session-files/{fileId:guid}", async (Guid studentId, Guid iepId, Guid fileId, HttpContext http,
                ICommandHandler<OpenGuardianSessionFileCommand, IepFileContent> h, CancellationToken ct) =>
                IepFileHttp.Serve(http, await h.HandleAsync(new OpenGuardianSessionFileCommand(studentId, iepId, fileId), ct)))
            .WithName("Iep.OpenGuardianSessionFile");
    }
}
