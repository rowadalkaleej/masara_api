using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Diagnosis.Contracts.Evaluations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using P = Diagnosis.Contracts.DiagnosisPermissions;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>Evaluations (plan A6) and the parent area (A7). Staff access is checked in the handlers against the
/// student; the parent routes need <c>students.my_children.view</c> and a guardian link with access.</summary>
internal sealed class EvaluationEndpoints : IEndpoint
{
    private const string MyChildrenView = "students.my_children.view";

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder s = app.MapGroup("/api/v1/diagnosis/students/{studentId:guid}/evaluations").WithTags("Diagnosis: evaluations").RequireAuthorization();

        s.MapGet("/", async (Guid studentId, IQueryHandler<ListEvaluationsQuery, IReadOnlyList<EvaluationListItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListEvaluationsQuery(studentId), ct)))
            .WithName("Diagnosis.ListEvaluations");

        s.MapPost("/", async (Guid studentId, [FromBody] StartRequest body, ICommandHandler<StartEvaluationCommand, EvaluationDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new StartEvaluationCommand(studentId, body.TypeId, body.Reason), ct), x => $"/api/v1/diagnosis/evaluations/{x.Id}"))
            .WithName("Diagnosis.StartEvaluation");

        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis/evaluations").WithTags("Diagnosis: evaluations").RequireAuthorization();

        g.MapGet("/my-tasks", async (IQueryHandler<MyEvaluationTasksQuery, IReadOnlyList<EvaluationTask>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new MyEvaluationTasksQuery(), ct)))
            .RequireAnyPermission(P.EvaluationsFill, P.EvaluationsManage, P.EvaluationsApprove).WithName("Diagnosis.MyEvaluationTasks");

        g.MapGet("/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetEvaluationQuery, EvaluationDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetEvaluationQuery(id), ct), x => x.Version))
            .WithName("Diagnosis.GetEvaluation");

        g.MapPost("/{id:guid}/items", async (Guid id, [FromBody] AddItemRequest body, ICommandHandler<AddEvaluationItemCommand, EvaluationDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new AddEvaluationItemCommand(id, body.SkillId, body.DisciplineId, body.SubjectId,
                    body.Respondent ?? "Staff", body.Unit, body.Threshold, body.HigherIsBetter ?? true), ct)))
            .WithName("Diagnosis.AddEvaluationItem");

        g.MapDelete("/{id:guid}/items/{itemId:guid}", async (Guid id, Guid itemId, [FromQuery] string? reason,
                ICommandHandler<RemoveEvaluationItemCommand, EvaluationDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new RemoveEvaluationItemCommand(id, itemId, reason), ct)))
            .WithName("Diagnosis.RemoveEvaluationItem");

        g.MapPut("/{id:guid}/weak-below", async (Guid id, [FromBody] WeakBelowRequest body, ICommandHandler<SetEvaluationWeakBelowCommand, EvaluationDetails> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetEvaluationWeakBelowCommand(id, body.WeakBelow), ct)))
            .WithName("Diagnosis.SetEvaluationWeakBelow");

        g.MapPut("/{id:guid}/sections/{sectionId:guid}/assignee", async (Guid id, Guid sectionId, [FromBody] AssignRequest body,
                ICommandHandler<AssignSectionCommand, EvaluationDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new AssignSectionCommand(id, sectionId, body.AssigneeId), ct)))
            .WithName("Diagnosis.AssignSection");

        g.MapPut("/{id:guid}/sections/{sectionId:guid}", async (Guid id, Guid sectionId, [FromBody] SaveRequest body,
                ICommandHandler<SaveSectionCommand, EvaluationDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SaveSectionCommand(id, sectionId, body.Answers ?? [], body.Strengths, body.Weaknesses), ct)))
            .WithName("Diagnosis.SaveSection");

        g.MapPost("/{id:guid}/sections/{sectionId:guid}/submit", async (Guid id, Guid sectionId, ICommandHandler<SubmitSectionCommand, EvaluationDetails> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SubmitSectionCommand(id, sectionId), ct)))
            .WithName("Diagnosis.SubmitSection");

        g.MapPost("/{id:guid}/sections/{sectionId:guid}/return", async (Guid id, Guid sectionId, [FromBody] ReasonRequest body,
                ICommandHandler<ReturnSectionCommand, EvaluationDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ReturnSectionCommand(id, sectionId, body.Reason ?? string.Empty), ct)))
            .WithName("Diagnosis.ReturnSection");

        g.MapPut("/{id:guid}/decisions", async (Guid id, [FromBody] DecisionsRequest body, HttpContext http, ICommandHandler<SetDecisionsCommand, EvaluationDetails> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetDecisionsCommand(id, body.Decisions ?? [], body.Summary, IfMatch.Read(http.Request)), ct),
                    x => x.Version))
            .WithName("Diagnosis.SetDecisions");

        g.MapPost("/{id:guid}/approve", async (Guid id, [FromBody] ApproveRequest body, HttpContext http, ICommandHandler<ApproveEvaluationCommand, EvaluationDetails> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ApproveEvaluationCommand(id, body.ParentVisibility ?? string.Empty, body.Summary, IfMatch.Read(http.Request)), ct),
                    x => x.Version))
            .WithName("Diagnosis.ApproveEvaluation");

        g.MapPost("/{id:guid}/cancel", async (Guid id, [FromBody] ReasonRequest body, ICommandHandler<CancelEvaluationCommand, EvaluationDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new CancelEvaluationCommand(id, body.Reason), ct)))
            .WithName("Diagnosis.CancelEvaluation");

        g.MapGet("/{id:guid}/comparison", async (Guid id, IQueryHandler<GetComparisonQuery, EvaluationComparison> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetComparisonQuery(id), ct)))
            .WithName("Diagnosis.Comparison");

        RouteGroupBuilder p = app.MapGroup("/api/v1/diagnosis/my-children/{studentId:guid}").WithTags("Diagnosis: parents");

        p.MapGet("/diagnoses", async (Guid studentId, IQueryHandler<ChildDiagnosesQuery, IReadOnlyList<ChildDiagnosisItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ChildDiagnosesQuery(studentId), ct)))
            .RequirePermission(MyChildrenView).WithName("Diagnosis.ChildDiagnoses");

        p.MapGet("/questionnaires", async (Guid studentId, IQueryHandler<ChildQuestionnairesQuery, IReadOnlyList<Questionnaire>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ChildQuestionnairesQuery(studentId), ct)))
            .RequirePermission(MyChildrenView).WithName("Diagnosis.ChildQuestionnaires");

        p.MapPut("/questionnaires/{evaluationId:guid}", async (Guid studentId, Guid evaluationId, [FromBody] QuestionnaireRequest body,
                ICommandHandler<SaveQuestionnaireCommand, Questionnaire> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SaveQuestionnaireCommand(studentId, evaluationId, body.Answers ?? []), ct)))
            .RequirePermission(MyChildrenView).WithName("Diagnosis.SaveQuestionnaire");

        p.MapGet("/evaluations", async (Guid studentId, IQueryHandler<ChildEvaluationsQuery, IReadOnlyList<SharedEvaluation>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ChildEvaluationsQuery(studentId), ct)))
            .RequirePermission(MyChildrenView).WithName("Diagnosis.ChildEvaluations");
    }

    internal sealed record StartRequest(Guid TypeId, string? Reason);

    internal sealed record AddItemRequest(Guid SkillId, Guid? DisciplineId, Guid? SubjectId, string? Respondent, string? Unit, decimal? Threshold, bool? HigherIsBetter);

    internal sealed record WeakBelowRequest(int WeakBelow);

    internal sealed record AssignRequest(Guid? AssigneeId);

    internal sealed record SaveRequest(IReadOnlyList<AnswerInput>? Answers, string? Strengths, string? Weaknesses);

    internal sealed record ReasonRequest(string? Reason);

    internal sealed record DecisionsRequest(IReadOnlyList<DecisionInput>? Decisions, string? Summary);

    internal sealed record ApproveRequest(string? ParentVisibility, string? Summary);

    internal sealed record QuestionnaireRequest(IReadOnlyList<AnswerInput>? Answers);
}
