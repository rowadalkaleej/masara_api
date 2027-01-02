using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Iep.Contracts;
using Iep.Contracts.Absences;
using Iep.Contracts.Rooms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The Rooms of a branch. There is no delete: a Room is deactivated, and can be activated again.</summary>
internal sealed class RoomEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/branches/{branchId:guid}/rooms").WithTags("Iep: rooms");

        g.MapGet("/", async (Guid branchId, IQueryHandler<ListRoomsQuery, IReadOnlyList<RoomItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListRoomsQuery(branchId), ct)))
            .RequireBranchPermission(IepPermissions.RoomsManage).WithName("Iep.ListRooms");

        g.MapGet("/lookup", async (Guid branchId, IQueryHandler<RoomLookupQuery, IReadOnlyList<RoomSummary>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new RoomLookupQuery(branchId), ct)))
            .RequireBranchPermission(IepPermissions.RoomsManage).WithName("Iep.RoomLookup");

        g.MapGet("/{id:guid}", async (Guid branchId, Guid id, HttpContext http, IQueryHandler<GetRoomQuery, RoomItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetRoomQuery(branchId, id), ct), r => r.Version))
            .RequireBranchPermission(IepPermissions.RoomsManage).WithName("Iep.GetRoom");

        g.MapPost("/", async (Guid branchId, [FromBody] RoomRequest body, ICommandHandler<AddRoomCommand, RoomItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new AddRoomCommand(branchId, body.Name), ct), r => $"/api/v1/iep/branches/{branchId}/rooms/{r.Id}"))
            .RequireBranchPermission(IepPermissions.RoomsManage).WithName("Iep.AddRoom");

        g.MapPut("/{id:guid}", async (Guid branchId, Guid id, HttpContext http, [FromBody] RoomRequest body,
                ICommandHandler<RenameRoomCommand, RoomItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RenameRoomCommand(branchId, id, body.Name, IfMatch.Read(http.Request)), ct), r => r.Version))
            .RequireBranchPermission(IepPermissions.RoomsManage).WithName("Iep.RenameRoom");

        g.MapPost("/{id:guid}/deactivate", async (Guid branchId, Guid id, ICommandHandler<DeactivateRoomCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeactivateRoomCommand(branchId, id), ct)))
            .RequireBranchPermission(IepPermissions.RoomsManage).WithName("Iep.DeactivateRoom");

        g.MapPost("/{id:guid}/activate", async (Guid branchId, Guid id, ICommandHandler<ActivateRoomCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new ActivateRoomCommand(branchId, id), ct)))
            .RequireBranchPermission(IepPermissions.RoomsManage).WithName("Iep.ActivateRoom");
    }

    internal sealed record RoomRequest(string? Name);
}

/// <summary>The absences of a branch's teachers and specialists. One is added with the time-off action of the host, which a
/// Day off shares.</summary>
internal sealed class AbsenceEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/branches/{branchId:guid}/absences").WithTags("Iep: absences");

        g.MapGet("/", async (Guid branchId, [FromQuery] Guid? teacherId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
                IQueryHandler<ListAbsencesQuery, IReadOnlyList<AbsenceItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListAbsencesQuery(branchId, teacherId, from, to), ct)))
            .RequireBranchPermission(IepPermissions.AbsencesManage).WithName("Iep.ListAbsences");

        g.MapGet("/teachers", async (Guid branchId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery] int? pageSize,
                [FromQuery] string? sort, IQueryHandler<ListAbsenceTeachersQuery, PageResponse<AbsenceTeacher>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListAbsenceTeachersQuery(branchId, search, page ?? 1, pageSize ?? 20, sort), ct)))
            .RequireBranchPermission(IepPermissions.AbsencesManage).WithName("Iep.ListAbsenceTeachers");

        g.MapDelete("/{id:guid}", async (Guid branchId, Guid id, ICommandHandler<RemoveAbsenceCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemoveAbsenceCommand(branchId, id), ct)))
            .RequireBranchPermission(IepPermissions.AbsencesManage).WithName("Iep.RemoveAbsence");
    }
}

internal static class R
{
    public static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static IResult NoContent(Result result) => result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();

    public static IResult Created<T>(Result<T> result, Func<T, string> location) =>
        result.IsSuccess ? TypedResults.Created(location(result.Value!), result.Value) : result.ToProblem();

    public static IResult OkWithETag<T>(HttpContext http, Result<T> result, Func<T, uint> version)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, version(result.Value!));
        }

        return Ok(result);
    }
}
