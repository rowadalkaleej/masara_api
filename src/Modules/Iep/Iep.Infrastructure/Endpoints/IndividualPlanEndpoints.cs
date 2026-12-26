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

    internal sealed record AgeRangeRequest(Guid? AgeRangeId);

    internal sealed record TemplateRequest(Guid? TemplateId);

    internal sealed record SettingsRequest(IepSettingsValues? Settings);

    internal sealed record PresentLevelRequest(IepText? Strengths, IepText? Needs);

    internal sealed record TextRequest(string? Text);
}
