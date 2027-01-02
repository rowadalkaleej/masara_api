using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The sections of an educational diagnosis. A sign-in only on the routes; the handlers answer 404 to anyone who does
/// not read the student's diagnosis, and 403 to a reader who may not do it.</summary>
internal sealed class SectionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: sections").RequireAuthorization();

        g.MapGet("/educational-diagnoses/{id:guid}/section-options",
                async (Guid id, IQueryHandler<ListSectionOptionsQuery, IReadOnlyList<SectionOption>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListSectionOptionsQuery(id), ct)))
            .WithName("Diagnosis.ListSectionOptions");

        g.MapGet("/educational-diagnoses/{id:guid}/assignees",
                async (Guid id, [FromQuery] string? search, [FromQuery] string? sort, IQueryHandler<ListSectionAssigneesQuery, IReadOnlyList<SectionAssignee>> h,
                    CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListSectionAssigneesQuery(id, search, sort), ct)))
            .WithName("Diagnosis.ListSectionAssignees");

        g.MapPost("/educational-diagnoses/{id:guid}/sections",
                async (Guid id, [FromBody] PickRequest body, HttpContext http, ICommandHandler<PickSectionCommand, EducationalDiagnosisItem> h, CancellationToken ct) =>
                    R.CreatedWithETag(http, await h.HandleAsync(new PickSectionCommand(id, body.DisciplineId, body.AssigneeId, IfMatch.Read(http.Request)), ct),
                        d => d.Version, _ => $"/api/v1/diagnosis/educational-diagnoses/{id}"))
            .WithName("Diagnosis.PickSection");

        g.MapGet("/sections/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetSectionQuery, SectionDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetSectionQuery(id), ct), s => s.Version))
            .WithName("Diagnosis.GetSection");

        g.MapPut("/sections/{id:guid}/assignee",
                async (Guid id, [FromBody] AssignRequest body, HttpContext http, ICommandHandler<AssignSectionCommand, SectionDetails> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new AssignSectionCommand(id, body.AssigneeId, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Diagnosis.AssignSection");

        g.MapPut("/sections/{id:guid}",
                async (Guid id, [FromBody] SaveRequest body, HttpContext http, ICommandHandler<SaveSectionCommand, SectionDetails> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new SaveSectionCommand(id, body.Observations, body.Strengths, body.Needs, body.Note, body.IsNoteInternal,
                        body.Tools, body.Answers, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Diagnosis.SaveSection");

        g.MapGet("/sections/{id:guid}/tool-options",
                async (Guid id, IQueryHandler<ListToolOptionsQuery, IReadOnlyList<CatalogName>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListToolOptionsQuery(id), ct)))
            .WithName("Diagnosis.ListToolOptions");

        g.MapGet("/sections/{id:guid}/item-options",
                async (Guid id, IQueryHandler<ListItemOptionsQuery, IReadOnlyList<SectionItemOption>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListItemOptionsQuery(id), ct)))
            .WithName("Diagnosis.ListItemOptions");

        g.MapPost("/sections/{id:guid}/items",
                async (Guid id, [FromBody] AddItemsRequest body, HttpContext http, ICommandHandler<AddSectionItemsCommand, SectionDetails> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new AddSectionItemsCommand(id, body.SkillItemIds, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Diagnosis.AddSectionItems");

        g.MapPost("/sections/{id:guid}/items/{itemId:guid}/remove",
                async (Guid id, Guid itemId, HttpContext http, ICommandHandler<RemoveSectionItemCommand, SectionDetails> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new RemoveSectionItemCommand(id, itemId, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Diagnosis.RemoveSectionItem");

        g.MapGet("/sections/{id:guid}/checklist-options",
                async (Guid id, IQueryHandler<ListChecklistOptionsQuery, IReadOnlyList<SectionChecklistOption>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListChecklistOptionsQuery(id), ct)))
            .WithName("Diagnosis.ListChecklistOptions");

        g.MapPost("/sections/{id:guid}/checklists",
                async (Guid id, [FromBody] AddChecklistRequest body, HttpContext http, ICommandHandler<AddSectionChecklistCommand, SectionDetails> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new AddSectionChecklistCommand(id, body.ChecklistId, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Diagnosis.AddSectionChecklist");

        g.MapPut("/sections/{id:guid}/outside-report", SaveOutsideReportAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(SaveOutsideReportCommand.MaxBytes + 1024 * 1024))
            .WithName("Diagnosis.SaveOutsideReport");

        g.MapGet("/sections/{id:guid}/outside-report/file",
                async (Guid id, HttpContext http, ICommandHandler<OpenOutsideReportCommand, OutsideReportContent> h, CancellationToken ct) =>
                {
                    Result<OutsideReportContent> result = await h.HandleAsync(new OpenOutsideReportCommand(id), ct);
                    return result.IsSuccess ? UploadHttp.PrivateFile(http, result.Value!.Content, result.Value.ContentType, result.Value.FileName) : result.ToProblem();
                })
            .WithName("Diagnosis.OpenOutsideReport");

        g.MapGet("/sections/{id:guid}/outside-report/openings",
                async (Guid id, IQueryHandler<ListOutsideReportOpeningsQuery, IReadOnlyList<MedicalFileOpeningItem>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListOutsideReportOpeningsQuery(id), ct)))
            .WithName("Diagnosis.ListOutsideReportOpenings");

        g.MapPost("/sections/{id:guid}/sign",
                async (Guid id, [FromBody] SignRequest body, HttpContext http, ICommandHandler<SignSectionCommand, SectionDetails> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new SignSectionCommand(id, body.Proposals, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Diagnosis.SignSection");

        g.MapPost("/sections/{id:guid}/return",
                async (Guid id, [FromBody] ReturnRequest body, HttpContext http, ICommandHandler<ReturnSectionCommand, SectionDetails> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new ReturnSectionCommand(id, body.Reason, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Diagnosis.ReturnSection");

        g.MapGet("/sections/mine", async (IQueryHandler<ListMySectionsQuery, IReadOnlyList<MySection>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMySectionsQuery(), ct)))
            .WithName("Diagnosis.ListMySections");

        g.MapGet("/sections/to-reassign", async (IQueryHandler<ListSectionsToReassignQuery, IReadOnlyList<SectionToReassign>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListSectionsToReassignQuery(), ct)))
            .WithName("Diagnosis.ListSectionsToReassign");
    }

    /// <summary>Multipart form: a <c>centreName</c> field and a file field <c>file</c>.</summary>
    private static async Task<IResult> SaveOutsideReportAsync(
        Guid id, HttpContext http, IFormFile? file, [FromForm] string? centreName,
        [FromServices] ICommandHandler<SaveOutsideReportCommand, SectionDetails> handler, CancellationToken ct)
    {
        if (file?.Length > SaveOutsideReportCommand.MaxBytes)
        {
            return Result.Failure(DiagnosisErrors.ConsentFileTooLarge).ToProblem();
        }

        byte[]? content = file is null ? null : await UploadHttp.ReadAsync(file, ct);
        return R.OkWithETag(http,
            await handler.HandleAsync(new SaveOutsideReportCommand(id, centreName, file?.FileName, content, IfMatch.Read(http.Request)), ct), s => s.Version);
    }

    internal sealed record PickRequest(Guid? DisciplineId, Guid? AssigneeId);

    internal sealed record AssignRequest(Guid? AssigneeId);

    internal sealed record AddItemsRequest(IReadOnlyList<Guid>? SkillItemIds);

    internal sealed record AddChecklistRequest(Guid? ChecklistId);

    internal sealed record SignRequest(IReadOnlyList<DecisionInput>? Proposals);

    internal sealed record ReturnRequest(string? Reason);

    internal sealed record SaveRequest(
        string? Observations, string? Strengths, string? Needs, string? Note, bool? IsNoteInternal, IReadOnlyList<ToolResultInput>? Tools,
        IReadOnlyList<AnswerInput>? Answers);
}
