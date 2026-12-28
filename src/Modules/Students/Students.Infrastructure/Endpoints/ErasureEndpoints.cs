using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Students.Contracts;
using Students.Contracts.Erasure;

namespace Students.Infrastructure.Endpoints;

/// <summary>Erasing a student (masara_docs, ADR 1): the requests, the holds, and the end of a period. An erasure cannot be undone, so unlike the other
/// routes of a student each of these asks for its permission itself.</summary>
internal sealed class ErasureEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/students").WithTags("Students: erasure");

        g.MapPost("/{id:guid}/erasure-requests", async (Guid id, [FromBody] ErasureRequestInput body,
                ICommandHandler<RecordErasureRequestCommand, ErasureRequestItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new RecordErasureRequestCommand(id, body), ct), r => $"/api/v1/students/erasure-requests/{r.Id}"))
            .RequirePermission(StudentsPermissions.ErasureRequest)
            .WithName("Students.RecordErasureRequest");

        g.MapGet("/erasure-requests", async ([FromQuery] bool? open, [FromQuery] Guid? studentId, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListErasureRequestsQuery, PageResponse<ErasureRequestItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListErasureRequestsQuery(open, studentId, page ?? 1, pageSize ?? 20), ct)))
            .RequireAnyPermission(StudentsPermissions.ErasureRequest, StudentsPermissions.ErasureDecide)
            .WithName("Students.ListErasureRequests");

        g.MapGet("/erasure-requests/{requestId:guid}", async (Guid requestId, IQueryHandler<GetErasureRequestQuery, ErasureRequestItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetErasureRequestQuery(requestId), ct)))
            .RequireAnyPermission(StudentsPermissions.ErasureRequest, StudentsPermissions.ErasureDecide)
            .WithName("Students.GetErasureRequest");

        g.MapGet("/erasure-requests/{requestId:guid}/preview", async (Guid requestId, IQueryHandler<GetErasurePreviewQuery, ErasurePreview> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetErasurePreviewQuery(requestId), ct)))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.GetErasurePreview");

        g.MapPost("/erasure-requests/{requestId:guid}/approve", async (Guid requestId, [FromBody] ApproveRequest body,
                ICommandHandler<ApproveErasureRequestCommand, ErasureApproved> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ApproveErasureRequestCommand(requestId, body.Parts, body.Tell, body.Note), ct)))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.ApproveErasureRequest");

        g.MapPost("/erasure-requests/{requestId:guid}/refuse", async (Guid requestId, [FromBody] RefuseRequest body,
                ICommandHandler<RefuseErasureRequestCommand, ErasureRequestItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new RefuseErasureRequestCommand(requestId, body.Reason, body.Tell, body.Note), ct)))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.RefuseErasureRequest");

        g.MapPost("/erasure-requests/{requestId:guid}/extend", async (Guid requestId, [FromBody] ExtendRequest body,
                ICommandHandler<ExtendErasureRequestCommand, ErasureRequestItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ExtendErasureRequestCommand(requestId, body.Days ?? 0, body.Reason, body.Tell), ct)))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.ExtendErasureRequest");

        g.MapGet("/erasure-holds", async ([FromQuery] Guid? studentId, IQueryHandler<ListErasureHoldsQuery, IReadOnlyList<ErasureHoldItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListErasureHoldsQuery(studentId), ct)))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.ListErasureHolds");

        g.MapPost("/{id:guid}/erasure-hold", async (Guid id, [FromBody] HoldRequest body, ICommandHandler<PlaceErasureHoldCommand, ErasureHoldItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new PlaceErasureHoldCommand(id, body.Reason, body.Note), ct), _ => $"/api/v1/students/erasure-holds?studentId={id}"))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.PlaceErasureHold");

        g.MapPost("/{id:guid}/erasure-hold/lift", async (Guid id, ICommandHandler<LiftErasureHoldCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new LiftErasureHoldCommand(id), ct)))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.LiftErasureHold");

        g.MapGet("/ended-periods", async (IQueryHandler<ListEndedPeriodsQuery, EndedPeriods> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListEndedPeriodsQuery(), ct)))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.ListEndedPeriods");

        g.MapPost("/{id:guid}/erase", async (Guid id, [FromBody] EraseRequest body, ICommandHandler<EraseEndedPeriodCommand, ErasedStudent> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new EraseEndedPeriodCommand(id, body.Parts), ct)))
            .RequirePermission(StudentsPermissions.ErasureDecide)
            .WithName("Students.EraseEndedPeriod");
    }

    internal sealed record ApproveRequest(IReadOnlyList<string>? Parts, bool? Tell, string? Note);

    internal sealed record RefuseRequest(string? Reason, bool? Tell, string? Note);

    internal sealed record ExtendRequest(int? Days, string? Reason, bool? Tell);

    internal sealed record HoldRequest(string? Reason, string? Note);

    internal sealed record EraseRequest(IReadOnlyList<string>? Parts);
}
