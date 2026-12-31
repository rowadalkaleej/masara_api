using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Students.Contracts.Scores;

namespace Students.Infrastructure.Endpoints;

/// <summary>Score sheets and results (students plan ST5). Permissions are checked in the handlers, in the group's or
/// student's branch.</summary>
internal sealed class ScoreEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/students/score-sheets").WithTags("Students: scores").RequireAuthorization();

        g.MapGet("/subjects", async ([FromQuery] Guid groupId, [FromQuery] Guid termId,
                IQueryHandler<ListScoreSheetSubjectsQuery, IReadOnlyList<ScoreSheetSubject>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListScoreSheetSubjectsQuery(groupId, termId), ct)))
            .WithName("Students.ListScoreSheetSubjects");

        g.MapGet("/", async ([FromQuery] Guid groupId, [FromQuery] Guid termId, [FromQuery] Guid gradeSubjectId, [FromQuery] int? period,
                IQueryHandler<GetScoreSheetQuery, ScoreSheet> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetScoreSheetQuery(groupId, termId, gradeSubjectId, period), ct)))
            .WithName("Students.GetScoreSheet");

        g.MapPut("/", async ([FromBody] SaveScoreSheetCommand body, ICommandHandler<SaveScoreSheetCommand, ScoreSheet> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(body, ct)))
            .WithName("Students.SaveScoreSheet");

        foreach (ScoreSheetAction action in Enum.GetValues<ScoreSheetAction>())
        {
            g.MapPost($"/{action.ToString().ToLowerInvariant()}", async ([FromBody] SheetRef body, ICommandHandler<ScoreSheetActionCommand, ScoreSheet> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ScoreSheetActionCommand(body.GroupId, body.TermId, body.GradeSubjectId, body.Period, action), ct)))
                .WithName($"Students.{action}ScoreSheet");
        }

        app.MapGet("/api/v1/students/{id:guid}/results", async (Guid id, [FromQuery] Guid? academicYearId,
                IQueryHandler<GetStudentResultsQuery, IReadOnlyList<YearResults>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetStudentResultsQuery(id, academicYearId), ct)))
            .RequireAuthorization().WithTags("Students: scores").WithName("Students.GetResults");

        app.MapGet("/api/v1/students/results/groups/{groupId:guid}", async (Guid groupId,
                IQueryHandler<GetGroupResultsQuery, IReadOnlyList<GroupResultRow>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetGroupResultsQuery(groupId), ct)))
            .RequireAuthorization().WithTags("Students: scores").WithName("Students.GetGroupResults");

        app.MapGet("/api/v1/students/results/waiting", async (IQueryHandler<ListWaitingYearResultsQuery, IReadOnlyList<WaitingYearResults>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListWaitingYearResultsQuery(), ct)))
            .RequireAuthorization().WithTags("Students: scores").WithName("Students.ListWaitingYearResults");

        RouteGroupBuilder y = app.MapGroup("/api/v1/students/enrolments/{enrolmentId:guid}/year-result").WithTags("Students: scores").RequireAuthorization();

        y.MapPut("/", async (Guid enrolmentId, [FromBody] YearResultRequest body, HttpContext http,
                ICommandHandler<SaveYearResultCommand, YearResultItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SaveYearResultCommand(enrolmentId, body.ConductMark, body.AttendanceNote, body.Result, body.Session,
                    body.GeneralNote, body.IssuedOn, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Students.SaveYearResult");

        y.MapPost("/approve", async (Guid enrolmentId, HttpContext http, ICommandHandler<ApproveYearResultCommand, YearResultItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ApproveYearResultCommand(enrolmentId, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Students.ApproveYearResult");

        y.MapPost("/publish", async (Guid enrolmentId, HttpContext http, ICommandHandler<PublishYearResultCommand, YearResultItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new PublishYearResultCommand(enrolmentId, IfMatch.Read(http.Request)), ct), r => r.Version))
            .WithName("Students.PublishYearResult");
    }

    internal sealed record SheetRef(Guid GroupId, Guid TermId, Guid GradeSubjectId, int? Period);

    internal sealed record YearResultRequest(
        decimal? ConductMark, string? AttendanceNote, string? Result, int? Session, string? GeneralNote, DateOnly? IssuedOn);
}
