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

        g.MapGet("/sessions/mine", async ([FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string? sort,
                IQueryHandler<ListMySessionsQuery, PageResponse<MyStudentSessions>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMySessionsQuery(page ?? 1, pageSize ?? 20, sort), ct)))
            .WithName("Iep.ListMySessions");

        g.MapPut("/sessions/{sessionId:guid}/planned-date", async (Guid sessionId, [FromBody] PlannedDateRequest b, HttpContext http,
                ICommandHandler<SetPlannedDateCommand, IepSession> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetPlannedDateCommand(sessionId, b.PlannedDate, b.HolderId, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.SetPlannedDate");

        g.MapGet("/sessions/mine/needing-action", async ([FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListMySessionsNeedingActionQuery, PageResponse<SessionNeedingAction>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMySessionsNeedingActionQuery(page ?? 1, pageSize ?? 20), ct)))
            .WithName("Iep.ListMySessionsNeedingAction");

        g.MapGet("/sessions/mine/today", async (IQueryHandler<GetMyTodayQuery, MyToday> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetMyTodayQuery(), ct)))
            .WithName("Iep.GetMyToday");

        g.MapGet("/sessions/mine/week", async ([FromQuery] DateOnly? week, IQueryHandler<GetMyWeekQuery, MyWeek> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetMyWeekQuery(week), ct)))
            .WithName("Iep.GetMyWeek");

        g.MapGet("/sessions/groups/{groupId:guid}", async (Guid groupId, IQueryHandler<GetSessionGroupQuery, SessionGroup> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetSessionGroupQuery(groupId), ct)))
            .WithName("Iep.GetSessionGroup");

        g.MapPost("/sessions/groups/{groupId:guid}/start", async (Guid groupId, ICommandHandler<StartSessionGroupCommand, SessionGroup> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new StartSessionGroupCommand(groupId), ct)))
            .WithName("Iep.StartSessionGroup");

        RouteGroupBuilder one = g.MapGroup("/sessions/{sessionId:guid}");
        MapRecord(one);
        MapAround(one);
    }

    /// <summary>One session and what is recorded in it. Each change answers with the session as <c>GET</c> gives it.</summary>
    private static void MapRecord(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Guid sessionId, HttpContext http, IQueryHandler<GetSessionQuery, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetSessionQuery(sessionId), ct), s => s.Version))
            .WithName("Iep.GetSession");

        g.MapPost("/start", async (Guid sessionId, [FromBody] StartRequest? b, HttpContext http, ICommandHandler<StartSessionCommand, IepSessionRecord> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new StartSessionCommand(sessionId, IfMatch.Read(http.Request), b?.AlreadyHeld ?? false), ct), s => s.Version))
            .WithName("Iep.StartSession");

        g.MapPost("/undo-start", async (Guid sessionId, HttpContext http, ICommandHandler<UndoSessionStartCommand, IepSessionRecord> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UndoSessionStartCommand(sessionId, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.UndoSessionStart");

        g.MapPut("/record", async (Guid sessionId, [FromBody] RecordRequest b, HttpContext http, ICommandHandler<RecordSessionCommand, IepSessionRecord> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new RecordSessionCommand(sessionId, b.Record, b.KeepRunning, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.RecordSession");

        g.MapPost("/sign", async (Guid sessionId, [FromBody] SignRequest b, HttpContext http, ICommandHandler<SignSessionCommand, IepSessionRecord> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new SignSessionCommand(sessionId, b.Record, b.FinishLater, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.SignSession");

        g.MapPost("/complete", async (Guid sessionId, [FromBody] CompleteRequest b, HttpContext http,
                ICommandHandler<CompleteSessionCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new CompleteSessionCommand(sessionId, b.Record, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.CompleteSession");
    }

    /// <summary>What happens around the record. Each answers with the session in the same way.</summary>
    private static void MapAround(RouteGroupBuilder g)
    {
        g.MapPost("/not-held", async (Guid sessionId, [FromBody] NotHeldRequest b, HttpContext http,
                ICommandHandler<MarkSessionNotHeldCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new MarkSessionNotHeldCommand(sessionId, b.Reason, b.Text, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.MarkSessionNotHeld");

        g.MapPost("/set-back", async (Guid sessionId, HttpContext http, ICommandHandler<SetSessionBackCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetSessionBackCommand(sessionId, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.SetSessionBack");

        g.MapPut("/substitute", async (Guid sessionId, [FromBody] SubstituteRequest b, HttpContext http,
                ICommandHandler<SetSubstituteCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetSubstituteCommand(sessionId, b.UserId, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.SetSubstitute");

        g.MapPost("/changes", async (Guid sessionId, [FromBody] ChangeRequest b, HttpContext http, ICommandHandler<ChangeSessionCommand, IepSessionRecord> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new ChangeSessionCommand(sessionId, b.Record, b.Reason, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.ChangeSession");

        g.MapPost("/changes/{changeId:guid}/accept", async (Guid sessionId, Guid changeId, HttpContext http,
                ICommandHandler<AcceptSessionChangeCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new AcceptSessionChangeCommand(sessionId, changeId, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.AcceptSessionChange");

        g.MapPost("/changes/{changeId:guid}/reject", async (Guid sessionId, Guid changeId, [FromBody] RejectChangeRequest b, HttpContext http,
                ICommandHandler<RejectSessionChangeCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new RejectSessionChangeCommand(sessionId, changeId, b.Reason, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.RejectSessionChange");

        g.MapPut("/guardian-view", async (Guid sessionId, [FromBody] SessionGuardianViewRequest b, HttpContext http,
                ICommandHandler<SetSessionGuardianViewCommand, IepSessionRecord> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new SetSessionGuardianViewCommand(sessionId, b.IsHidden, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Iep.SetSessionGuardianView");
    }

    internal sealed record StartRequest(bool AlreadyHeld);

    internal sealed record NotHeldRequest(string? Reason, string? Text);

    /// <param name="UserId">Null for nobody.</param>
    internal sealed record SubstituteRequest(Guid? UserId);

    internal sealed record ChangeRequest(SessionRecordValues? Record, string? Reason);

    internal sealed record RejectChangeRequest(string? Reason);

    internal sealed record SessionGuardianViewRequest(bool? IsHidden);

    internal sealed record PlannedDateRequest(DateOnly? PlannedDate, Guid? HolderId);

    internal sealed record RecordRequest(SessionRecordValues? Record, bool KeepRunning);

    internal sealed record SignRequest(SessionRecordValues? Record, bool FinishLater);

    internal sealed record CompleteRequest(SessionRecordValues? Record);
}
