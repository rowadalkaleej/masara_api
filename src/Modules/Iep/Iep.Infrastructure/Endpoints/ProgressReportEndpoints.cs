using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Reports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The progress reports for the staff, by the access rules of the IEP. A sign-in only on the routes: the handlers go by who the caller is for the student.</summary>
internal sealed class ProgressReportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder ofIep = app.MapGroup("/api/v1/iep/ieps/{id:guid}/reports").WithTags("Iep: progress reports").RequireAuthorization();

        ofIep.MapGet("/", async (Guid id, IQueryHandler<ListProgressReportsQuery, IReadOnlyList<ProgressReportSummary>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListProgressReportsQuery(id), ct)))
            .WithName("Iep.ListProgressReports");

        ofIep.MapPost("/", async (Guid id, [FromBody] CreateRequest b, HttpContext http, ICommandHandler<CreateProgressReportCommand, ProgressReportItem> h,
                CancellationToken ct) => Created(http, await h.HandleAsync(new CreateProgressReportCommand(id, b.FirstDay, b.LastDay, b.ReportRequestId), ct)))
            .WithName("Iep.CreateProgressReport");

        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/reports").WithTags("Iep: progress reports").RequireAuthorization();

        g.MapGet("/to-publish", async (IQueryHandler<ListReportsToPublishQuery, IReadOnlyList<ReportToPublish>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListReportsToPublishQuery(), ct)))
            .WithName("Iep.ListReportsToPublish");

        g.MapGet("/{reportId:guid}", async (Guid reportId, HttpContext http, IQueryHandler<GetProgressReportQuery, ProgressReportItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetProgressReportQuery(reportId), ct), r => r.Version))
            .WithName("Iep.GetProgressReport");

        g.MapPut("/{reportId:guid}/comment", async (Guid reportId, [FromBody] TextRequest b, HttpContext http,
                ICommandHandler<WriteReportCommentCommand, ProgressReportItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new WriteReportCommentCommand(reportId, b.Text, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Iep.WriteReportComment");

        g.MapPut("/{reportId:guid}/objectives/{objectiveId:guid}/comment", async (Guid reportId, Guid objectiveId, [FromBody] TextRequest b, HttpContext http,
                ICommandHandler<WriteReportObjectiveCommentCommand, ProgressReportItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new WriteReportObjectiveCommentCommand(reportId, objectiveId, b.Text, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Iep.WriteReportObjectiveComment");

        g.MapPut("/{reportId:guid}/objectives/{objectiveId:guid}/note", async (Guid reportId, Guid objectiveId, [FromBody] TextRequest b, HttpContext http,
                ICommandHandler<WriteReportNoteCommand, ProgressReportItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new WriteReportNoteCommand(reportId, objectiveId, b.Text, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Iep.WriteReportNote");

        g.MapPost("/{reportId:guid}/publish", async (Guid reportId, [FromBody] PublishRequest b, HttpContext http,
                ICommandHandler<PublishProgressReportCommand, ProgressReportItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new PublishProgressReportCommand(reportId, b.Fingerprint, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Iep.PublishProgressReport");

        g.MapPost("/{reportId:guid}/discard", async (Guid reportId, [FromBody] ReasonRequest b, HttpContext http,
                ICommandHandler<DiscardProgressReportCommand, ProgressReportItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new DiscardProgressReportCommand(reportId, b.Reason, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Iep.DiscardProgressReport");

        g.MapPost("/{reportId:guid}/new-version", async (Guid reportId, HttpContext http, ICommandHandler<MakeReportVersionCommand, ProgressReportItem> h,
                CancellationToken ct) => Created(http, await h.HandleAsync(new MakeReportVersionCommand(reportId), ct)))
            .WithName("Iep.MakeReportVersion");

        g.MapPost("/{reportId:guid}/withdraw", async (Guid reportId, [FromBody] ReasonRequest b, HttpContext http,
                ICommandHandler<WithdrawProgressReportCommand, ProgressReportItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new WithdrawProgressReportCommand(reportId, b.Reason, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Iep.WithdrawProgressReport");
    }

    private static IResult Created(HttpContext http, Result<ProgressReportItem> made)
    {
        if (made.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, made.Value!.Version);
        }

        return R.Created(made, r => $"/api/v1/iep/reports/{r.Id}");
    }

    internal sealed record CreateRequest(DateOnly? FirstDay, DateOnly? LastDay, Guid? ReportRequestId);

    internal sealed record TextRequest(string? Text);

    internal sealed record PublishRequest(string? Fingerprint);

    internal sealed record ReasonRequest(string? Reason);
}

/// <summary>What a guardian reads of the progress reports of their children. As on the page of the IEPs, being the child's guardian is the only thing that opens
/// them.</summary>
internal sealed class GuardianReportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/my-children").WithTags("Iep: guardian's view").RequireAuthorization();

        g.MapGet("/reports/unopened", async (IQueryHandler<ListUnopenedReportsQuery, IReadOnlyList<UnopenedReport>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListUnopenedReportsQuery(), ct)))
            .WithName("Iep.ListUnopenedReports");

        g.MapGet("/{studentId:guid}/reports", async (Guid studentId, IQueryHandler<ListGuardianReportsQuery, IReadOnlyList<GuardianReportSummary>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGuardianReportsQuery(studentId), ct)))
            .WithName("Iep.ListGuardianReports");

        // The first time is kept, as with the opening of a file.
        g.MapGet("/{studentId:guid}/reports/{reportId:guid}", async (Guid studentId, Guid reportId, ICommandHandler<OpenGuardianReportCommand, GuardianReport> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new OpenGuardianReportCommand(studentId, reportId), ct)))
            .WithName("Iep.OpenGuardianReport");
    }
}
