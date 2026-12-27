using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The sessions of an IEP, by the access rules of the other routes of the IEP, and those of the caller. None of these is for
/// guardians.</summary>
internal sealed class IepSessionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep").WithTags("Iep: Sessions").RequireAuthorization();

        g.MapGet("/ieps/{id:guid}/sessions", async (Guid id, [FromQuery] DateOnly? week, IQueryHandler<GetIepSessionsQuery, IepSessionWeek> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepSessionsQuery(id, week), ct)))
            .WithName("Iep.GetIepSessions");

        g.MapGet("/ieps/{id:guid}/session-services/{serviceId:guid}/sessions/undated", async (Guid id, Guid serviceId, [FromQuery] int? page,
                [FromQuery] int? pageSize, IQueryHandler<ListUndatedSessionsQuery, PageResponse<IepSession>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListUndatedSessionsQuery(id, serviceId, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Iep.ListUndatedSessions");

        g.MapPost("/ieps/{id:guid}/session-services/{serviceId:guid}/sessions", async (Guid id, Guid serviceId, HttpContext http,
                ICommandHandler<AddExtraSessionCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddExtraSessionCommand(id, serviceId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddExtraSession");

        g.MapGet("/sessions/mine", async ([FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListMySessionsQuery, PageResponse<MyStudentSessions>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMySessionsQuery(page ?? 1, pageSize ?? 20), ct)))
            .WithName("Iep.ListMySessions");

        g.MapPut("/sessions/{sessionId:guid}/planned-date", async (Guid sessionId, [FromBody] PlannedDateRequest b, HttpContext http,
                ICommandHandler<SetPlannedDateCommand, IepSession> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetPlannedDateCommand(sessionId, b.PlannedDate, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.SetPlannedDate");
    }

    internal sealed record PlannedDateRequest(DateOnly? PlannedDate);
}
