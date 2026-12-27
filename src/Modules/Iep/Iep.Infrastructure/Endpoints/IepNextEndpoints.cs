using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Iep.Infrastructure.Endpoints;

/// <summary>Preparing the next IEP, which objectives go on, reopening an IEP that ended and deleting a Draft, by the access rules of the other
/// routes of the IEP.</summary>
internal sealed class IepNextEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: Next IEP").RequireAuthorization();

        // The new Draft, with its own ETag: the IEP it is prepared from does not change.
        g.MapPost("/next", async (Guid id, HttpContext http, ICommandHandler<PrepareNextIepCommand, IepItem> h, CancellationToken ct) =>
            {
                Result<IepItem> made = await h.HandleAsync(new PrepareNextIepCommand(id, IfMatch.Read(http.Request)), ct);
                if (made.IsSuccess)
                {
                    IfMatch.WriteETag(http.Response, made.Value!.Version);
                }

                return R.Created(made, i => $"/api/v1/iep/ieps/{i.Id}");
            })
            .WithName("Iep.PrepareNextIep");

        g.MapGet("/carry-over", async (Guid id, IQueryHandler<GetIepCarryOverQuery, IepCarryOver> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepCarryOverQuery(id), ct)))
            .WithName("Iep.GetIepCarryOver");

        g.MapPost("/carry-over", async (Guid id, [FromBody] CarryOverRequest b, HttpContext http, ICommandHandler<CarryObjectivesOverCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new CarryObjectivesOverCommand(id, b.ObjectiveIds, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.CarryObjectivesOver");

        g.MapPost("/reopen", async (Guid id, [FromBody] ReopenRequest b, HttpContext http, ICommandHandler<ReopenIepCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ReopenIepCommand(id, b.Reason, b.EndDate, b.ConfirmedDays, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ReopenIep");

        // Not a DELETE: it needs a reason, and a body of a DELETE does not get through everywhere.
        g.MapPost("/delete", async (Guid id, [FromBody] DeleteRequest b, HttpContext http, ICommandHandler<DeleteDraftIepCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteDraftIepCommand(id, b.Reason, IfMatch.Read(http.Request)), ct)))
            .WithName("Iep.DeleteDraftIep");

        app.MapGet("/api/v1/iep/students/{studentId:guid}/ieps/new-draft",
                async (Guid studentId, IQueryHandler<GetIepNewDraftQuery, IepNewDraft> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new GetIepNewDraftQuery(studentId), ct)))
            .WithTags("Iep: Next IEP").RequireAuthorization().WithName("Iep.GetIepNewDraft");
    }

    internal sealed record CarryOverRequest(IReadOnlyList<Guid>? ObjectiveIds);

    internal sealed record ReopenRequest(string? Reason, DateOnly? EndDate, IReadOnlyList<DateOnly>? ConfirmedDays);

    internal sealed record DeleteRequest(string? Reason);
}
