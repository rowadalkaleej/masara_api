using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The end date of an Active IEP, completing and cancelling it, and a new Draft after that, by the access rules of the other
/// routes of the IEP.</summary>
internal sealed class IepEndingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: Ending").RequireAuthorization();

        g.MapPut("/end-date", async (Guid id, [FromBody] EndDateRequest b, HttpContext http, ICommandHandler<ChangeIepEndDateCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeIepEndDateCommand(id, b.EndDate, b.ConfirmedDays, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeIepEndDate");

        g.MapPost("/complete", async (Guid id, [FromBody] CompleteRequest? b, HttpContext http, ICommandHandler<CompleteIepCommand, IepCompletion> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new CompleteIepCommand(id, b?.EndAnyway ?? false, IfMatch.Read(http.Request)), ct), c => c.Iep.Version))
            .WithName("Iep.CompleteIep");

        g.MapPost("/cancel", async (Guid id, [FromBody] CancelRequest b, HttpContext http, ICommandHandler<CancelIepCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new CancelIepCommand(id, b.Reason, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.CancelIep");

        app.MapPost("/api/v1/iep/students/{studentId:guid}/ieps",
                async (Guid studentId, HttpContext http, ICommandHandler<MakeDraftIepCommand, IepItem> h, CancellationToken ct) =>
                {
                    Result<IepItem> made = await h.HandleAsync(new MakeDraftIepCommand(studentId), ct);
                    if (made.IsSuccess)
                    {
                        IfMatch.WriteETag(http.Response, made.Value!.Version);
                    }

                    return R.Created(made, i => $"/api/v1/iep/ieps/{i.Id}");
                })
            .WithTags("Iep: Ending").RequireAuthorization().WithName("Iep.MakeDraftIep");
    }

    internal sealed record EndDateRequest(DateOnly? EndDate, IReadOnlyList<DateOnly>? ConfirmedDays);

    /// <summary>The body can be left out.</summary>
    internal sealed record CompleteRequest(bool EndAnyway);

    internal sealed record CancelRequest(string? Reason);
}
