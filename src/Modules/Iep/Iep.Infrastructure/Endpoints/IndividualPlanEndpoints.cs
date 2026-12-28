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

        MapSetUp(g);
        MapEdits(g);
        MapObjectives(g);
        MapPendingObjectives(g);

        app.MapGet("/api/v1/iep/pending-objectives/mine",
                async (IQueryHandler<ListMyPendingObjectivesQuery, IReadOnlyList<MyPendingObjective>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListMyPendingObjectivesQuery(), ct)))
            .WithTags("Iep: IEPs").RequireAuthorization().WithName("Iep.ListMyPendingObjectives");
    }

    private static void MapSetUp(RouteGroupBuilder g)
    {
        g.MapGet("/set-up", async (Guid id, IQueryHandler<GetIepSetUpOptionsQuery, IepSetUpOptions> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepSetUpOptionsQuery(id), ct)))
            .WithName("Iep.GetIepSetUpOptions");

        g.MapPut("/age-range", async (Guid id, [FromBody] AgeRangeRequest body, HttpContext http,
                ICommandHandler<ChooseIepAgeRangeCommand, AgeRangeChosen> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChooseIepAgeRangeCommand(id, body.AgeRangeId, IfMatch.Read(http.Request)), ct), c => c.Iep.Version))
            .WithName("Iep.ChooseIepAgeRange");

        g.MapPut("/template", async (Guid id, [FromBody] TemplateRequest body, HttpContext http,
                ICommandHandler<SwitchIepTemplateCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SwitchIepTemplateCommand(id, body.TemplateId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.SwitchIepTemplate");

        g.MapPost("/start", async (Guid id, HttpContext http, ICommandHandler<StartIepCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new StartIepCommand(id, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.StartIep");
    }

    private static void MapEdits(RouteGroupBuilder g)
    {
        g.MapPut("/settings", async (Guid id, [FromBody] SettingsRequest body, HttpContext http,
                ICommandHandler<ChangeIepSettingsCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeIepSettingsCommand(id, body.Settings, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeIepSettings");

        g.MapPost("/present-levels", async (Guid id, [FromBody] NewPresentLevelRequest body, HttpContext http,
                ICommandHandler<AddPresentLevelCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(
                    http, await h.HandleAsync(new AddPresentLevelCommand(id, body.DomainId, body.Strengths, body.Needs, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddPresentLevel");

        g.MapPut("/present-levels/{levelId:guid}", async (Guid id, Guid levelId, [FromBody] PresentLevelRequest body, HttpContext http,
                ICommandHandler<ChangePresentLevelCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(
                    http, await h.HandleAsync(new ChangePresentLevelCommand(id, levelId, body.Strengths, body.Needs, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangePresentLevel");

        g.MapPut("/family-priorities", async (Guid id, [FromBody] TextRequest body, HttpContext http,
                ICommandHandler<ChangeFamilyPrioritiesCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeFamilyPrioritiesCommand(id, body.Text, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeFamilyPriorities");

        g.MapPut("/student-views", async (Guid id, [FromBody] TextRequest body, HttpContext http,
                ICommandHandler<ChangeStudentViewsCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeStudentViewsCommand(id, body.Text, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeStudentViews");
    }

    private static void MapObjectives(RouteGroupBuilder g)
    {
        g.MapGet("/objective-offer", async (Guid id, [FromQuery] Guid[]? points, IQueryHandler<GetIepObjectiveOfferQuery, IepObjectiveOffer> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetIepObjectiveOfferQuery(id, points ?? []), ct)))
            .WithName("Iep.GetIepObjectiveOffer");

        g.MapGet("/objectives/{objectiveId:guid}/chart",
                async (Guid id, Guid objectiveId, IQueryHandler<GetObjectiveChartQuery, IepObjectiveChart> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new GetObjectiveChartQuery(id, objectiveId), ct)))
            .WithName("Iep.GetObjectiveChart");

        g.MapPost("/objectives", async (Guid id, [FromBody] NewObjectiveRequest body, HttpContext http,
                ICommandHandler<AddIepObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddIepObjectiveCommand(id, body.ObjectiveId, body.PointIds, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddIepObjective");

        g.MapPut("/objectives/{objectiveId:guid}", async (Guid id, Guid objectiveId, [FromBody] ObjectiveRequest body, HttpContext http,
                ICommandHandler<ChangeIepObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(
                    http, await h.HandleAsync(new ChangeIepObjectiveCommand(
                        id, objectiveId, body.Objective, body.Reason, body.AnswersFlagId, IfMatch.Read(http.Request)), ct),
                    i => i.Version))
            .WithName("Iep.ChangeIepObjective");

        g.MapPut("/objectives/{objectiveId:guid}/responsible", async (Guid id, Guid objectiveId, [FromBody] ResponsibleRequest body, HttpContext http,
                ICommandHandler<ChangeResponsibleCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeResponsibleCommand(id, objectiveId, body.UserId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeResponsible");

        g.MapPut("/objectives/{objectiveId:guid}/baseline", async (Guid id, Guid objectiveId, [FromBody] BaselineRequest body, HttpContext http,
                ICommandHandler<CorrectBaselineCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(
                    http, await h.HandleAsync(new CorrectBaselineCommand(id, objectiveId, body.Baseline, body.BaselineOn, body.Reason, IfMatch.Read(http.Request)), ct),
                    i => i.Version))
            .WithName("Iep.CorrectBaseline");

        g.MapPost("/objectives/{objectiveId:guid}/stop", async (Guid id, Guid objectiveId, [FromBody] StopRequest body, HttpContext http,
                ICommandHandler<StopIepObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new StopIepObjectiveCommand(id, objectiveId, body.Reason, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.StopIepObjective");

        g.MapPost("/objectives/{objectiveId:guid}/master", async (Guid id, Guid objectiveId, [FromBody] MasterRequest body, HttpContext http,
                ICommandHandler<MasterIepObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new MasterIepObjectiveCommand(id, objectiveId, body.Reason, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.MasterIepObjective");

        g.MapPost("/objectives/{objectiveId:guid}/reopen", async (Guid id, Guid objectiveId, HttpContext http,
                ICommandHandler<ReopenIepObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ReopenIepObjectiveCommand(id, objectiveId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ReopenIepObjective");

        g.MapPost("/objectives/{objectiveId:guid}/review-flags/{flagId:guid}/answer", async (Guid id, Guid objectiveId, Guid flagId, [FromBody] FlagRequest body,
                HttpContext http, ICommandHandler<AnswerReviewFlagCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(
                    http, await h.HandleAsync(new AnswerReviewFlagCommand(id, objectiveId, flagId, body.Note, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AnswerReviewFlag");

        g.MapPost("/objectives/{objectiveId:guid}/review-flags/{flagId:guid}/dismiss", async (Guid id, Guid objectiveId, Guid flagId, [FromBody] FlagRequest body,
                HttpContext http, ICommandHandler<DismissReviewFlagCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(
                    http, await h.HandleAsync(new DismissReviewFlagCommand(id, objectiveId, flagId, body.Note, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.DismissReviewFlag");

        g.MapDelete("/objectives/{objectiveId:guid}", async (Guid id, Guid objectiveId, HttpContext http,
                ICommandHandler<RemoveIepObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveIepObjectiveCommand(id, objectiveId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveIepObjective");
    }

    private static void MapPendingObjectives(RouteGroupBuilder g)
    {
        g.MapPost("/pending-objectives", async (Guid id, [FromBody] NewPendingObjectiveRequest body, HttpContext http,
                ICommandHandler<WritePendingObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(
                    http,
                    await h.HandleAsync(new WritePendingObjectiveCommand(id, body.Wording, body.PointIds, body.DomainId, body.SubjectId, IfMatch.Read(http.Request)), ct),
                    i => i.Version))
            .WithName("Iep.WritePendingObjective");

        g.MapPut("/objectives/{objectiveId:guid}/wording", async (Guid id, Guid objectiveId, [FromBody] WordingRequest body, HttpContext http,
                ICommandHandler<RewordPendingObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RewordPendingObjectiveCommand(id, objectiveId, body.Wording, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RewordPendingObjective");

        g.MapPost("/objectives/{objectiveId:guid}/approve", async (Guid id, Guid objectiveId, HttpContext http,
                ICommandHandler<ApprovePendingObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ApprovePendingObjectiveCommand(id, objectiveId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ApprovePendingObjective");

        g.MapPost("/objectives/{objectiveId:guid}/reject", async (Guid id, Guid objectiveId, [FromBody] RejectRequest body, HttpContext http,
                ICommandHandler<RejectPendingObjectiveCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RejectPendingObjectiveCommand(id, objectiveId, body.Reason, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RejectPendingObjective");
    }

    internal sealed record AgeRangeRequest(Guid? AgeRangeId);

    internal sealed record TemplateRequest(Guid? TemplateId);

    internal sealed record SettingsRequest(IepSettingsValues? Settings);

    internal sealed record PresentLevelRequest(IepText? Strengths, IepText? Needs);

    internal sealed record NewPresentLevelRequest(Guid? DomainId, IepText? Strengths, IepText? Needs);

    internal sealed record TextRequest(string? Text);

    internal sealed record NewObjectiveRequest(Guid? ObjectiveId, IReadOnlyList<Guid>? PointIds);

    internal sealed record ObjectiveRequest(IepObjectiveValues? Objective, string? Reason, Guid? AnswersFlagId);

    internal sealed record ResponsibleRequest(Guid? UserId);

    internal sealed record BaselineRequest(decimal? Baseline, DateOnly? BaselineOn, string? Reason);

    internal sealed record StopRequest(string? Reason);

    internal sealed record FlagRequest(string? Note);

    internal sealed record MasterRequest(string? Reason);

    internal sealed record NewPendingObjectiveRequest(IepObjectiveWording? Wording, IReadOnlyList<Guid>? PointIds, Guid? DomainId, Guid? SubjectId);

    internal sealed record WordingRequest(IepObjectiveWording? Wording);

    internal sealed record RejectRequest(string? Reason);
}
