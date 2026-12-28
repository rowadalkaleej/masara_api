using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Iep.Contracts;
using Iep.Contracts.Schedules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The Class Schedule of a branch, for its Supervisors alone. A week is given by any day of it. A change answers with everything that can be another
/// by it, and an approval with the whole week.</summary>
internal sealed class ClassScheduleEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/branches/{branchId:guid}/class-schedule").WithTags("Iep: Class Schedule")
            .RequireBranchPermission(IepPermissions.ClassSchedulesManage);
        MapReads(g);

        g.MapPost("/places", async (Guid branchId, [FromBody] PlaceRequest b, HttpContext http,
                ICommandHandler<PlaceNextSessionCommand, ClassScheduleEdit> h, CancellationToken ct) =>
                OfItem(http, await h.HandleAsync(new PlaceNextSessionCommand(branchId, b.SessionServiceId, b.Day, b.RoomId, b.Priority), ct)))
            .WithName("Iep.PlaceNextSession");

        g.MapPut("/places/{sessionId:guid}", async (Guid branchId, Guid sessionId, [FromBody] ChangePlaceRequest b, HttpContext http,
                ICommandHandler<ChangePlaceCommand, ClassScheduleEdit> h, CancellationToken ct) =>
                OfItem(http, await h.HandleAsync(
                    new ChangePlaceCommand(branchId, sessionId, b.Day, b.RoomId, b.Priority, IfMatch.Read(http.Request)), ct)))
            .WithName("Iep.ChangePlace");

        g.MapDelete("/places/{sessionId:guid}", async (Guid branchId, Guid sessionId, HttpContext http,
                ICommandHandler<RemovePlaceCommand, ClassScheduleEdit> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new RemovePlaceCommand(branchId, sessionId, IfMatch.Read(http.Request)), ct)))
            .WithName("Iep.RemovePlace");

        g.MapPut("/places/{sessionId:guid}/group", async (Guid branchId, Guid sessionId, [FromBody] JoinGroupRequest b, HttpContext http,
                ICommandHandler<JoinGroupCommand, ClassScheduleEdit> h, CancellationToken ct) =>
                OfItem(http, await h.HandleAsync(new JoinGroupCommand(branchId, sessionId, b.WithSessionId, IfMatch.Read(http.Request)), ct)))
            .WithName("Iep.JoinGroup");

        g.MapDelete("/places/{sessionId:guid}/group", async (Guid branchId, Guid sessionId, HttpContext http,
                ICommandHandler<LeaveGroupCommand, ClassScheduleEdit> h, CancellationToken ct) =>
                OfItem(http, await h.HandleAsync(new LeaveGroupCommand(branchId, sessionId, IfMatch.Read(http.Request)), ct)))
            .WithName("Iep.LeaveGroup");

        g.MapPut("/order", async (Guid branchId, [FromBody] OrderRequest b, ICommandHandler<SetDayOrderCommand, ClassScheduleEdit> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetDayOrderCommand(branchId, b.TeacherId, b.Day, b.SessionIds), ct)))
            .WithName("Iep.SetDayOrder");

        g.MapPost("/copy", async (Guid branchId, [FromQuery] DateOnly? week, ICommandHandler<CopyPreviousWeekCommand, ClassSchedulePlanned> h,
                CancellationToken ct) => R.Ok(await h.HandleAsync(new CopyPreviousWeekCommand(branchId, week), ct)))
            .WithName("Iep.CopyPreviousWeek");

        g.MapPost("/fill", async (Guid branchId, [FromQuery] DateOnly? week, ICommandHandler<FillClassScheduleCommand, ClassSchedulePlanned> h,
                CancellationToken ct) => R.Ok(await h.HandleAsync(new FillClassScheduleCommand(branchId, week), ct)))
            .WithName("Iep.FillClassSchedule");

        g.MapPost("/approve", async (Guid branchId, [FromQuery] DateOnly? week, HttpContext http,
                ICommandHandler<ApproveClassScheduleCommand, ClassScheduleWeek> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ApproveClassScheduleCommand(branchId, week, IfMatch.Read(http.Request)), ct)))
            .WithName("Iep.ApproveClassSchedule");
    }

    private static void MapReads(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Guid branchId, [FromQuery] DateOnly? week, IQueryHandler<GetClassScheduleQuery, ClassScheduleWeek> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetClassScheduleQuery(branchId, week), ct)))
            .WithName("Iep.GetClassSchedule");

        g.MapGet("/days", async (Guid branchId, [FromQuery] DateOnly? week, [FromQuery] Guid? sessionId, [FromQuery] Guid? studentId,
                IQueryHandler<GetClassScheduleDaysQuery, IReadOnlyList<ClassScheduleChoice>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetClassScheduleDaysQuery(branchId, week, sessionId, studentId), ct)))
            .WithName("Iep.GetClassScheduleDays");

        g.MapGet("/to-place", async (Guid branchId, [FromQuery] DateOnly? week,
                IQueryHandler<GetSessionsToPlaceQuery, IReadOnlyList<ClassScheduleToPlace>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetSessionsToPlaceQuery(branchId, week), ct)))
            .WithName("Iep.GetSessionsToPlace");

        g.MapGet("/places/{sessionId:guid}/group", async (Guid branchId, Guid sessionId,
                IQueryHandler<GetGroupChoiceQuery, ClassScheduleGroupChoice> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetGroupChoiceQuery(branchId, sessionId), ct)))
            .WithName("Iep.GetGroupChoice");

        g.MapGet("/months/{month}", async (Guid branchId, string month, IQueryHandler<GetClassScheduleMonthQuery, ClassScheduleMonth> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetClassScheduleMonthQuery(branchId, month), ct)))
            .WithName("Iep.GetClassScheduleMonth");

        g.MapGet("/changes", async (Guid branchId, [FromQuery] DateOnly? week, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListClassScheduleChangesQuery, PageResponse<ClassScheduleChangeItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListClassScheduleChangesQuery(branchId, week, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Iep.ListClassScheduleChanges");
    }

    /// <summary>With the version of the item, which its next change names.</summary>
    private static IResult OfItem(HttpContext http, Result<ClassScheduleEdit> result) => R.OkWithETag(http, result, e => e.Item!.Version);

    internal sealed record PlaceRequest(Guid? SessionServiceId, DateOnly? Day, Guid? RoomId, string? Priority);

    internal sealed record ChangePlaceRequest(DateOnly? Day, Guid? RoomId, string? Priority);

    internal sealed record JoinGroupRequest(Guid? WithSessionId);

    internal sealed record OrderRequest(Guid? TeacherId, DateOnly? Day, IReadOnlyList<Guid>? SessionIds);
}
