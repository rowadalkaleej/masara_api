using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Diagnosis.Contracts.Records;
using Diagnosis.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;
using P = Diagnosis.Contracts.DiagnosisPermissions;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>A student's care team, diagnoses, attachments and disability profile (plan A4, A5). Access is checked in
/// the handlers against the student's branch and the caller's assignment (404 outside it).</summary>
internal sealed class RecordEndpoints : IEndpoint
{
    /// <summary>The upload limit of the host; the setting (at most 50 MB) is checked in the handler.</summary>
    private const long MaxUploadBytes = 51L * 1024 * 1024;

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis/students/{studentId:guid}").WithTags("Diagnosis: students").RequireAuthorization();

        g.MapGet("/rights", async (Guid studentId, IQueryHandler<GetStudentDiagnosisRightsQuery, StudentDiagnosisRights> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetStudentDiagnosisRightsQuery(studentId), ct)))
            .WithName("Diagnosis.Rights");

        g.MapGet("/care-team", async (Guid studentId, [FromQuery] Guid? academicYearId, IQueryHandler<ListCareTeamQuery, IReadOnlyList<CareTeamMemberItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListCareTeamQuery(studentId, academicYearId), ct)))
            .WithName("Diagnosis.ListCareTeam");

        g.MapPost("/care-team", async (Guid studentId, [FromBody] CareTeamMemberInput body, ICommandHandler<AddCareTeamMemberCommand, CareTeamMemberItem> h,
                CancellationToken ct) =>
                R.Created(await h.HandleAsync(new AddCareTeamMemberCommand(studentId, body), ct), x => $"/api/v1/diagnosis/students/{studentId}/care-team/{x.Id}"))
            .WithName("Diagnosis.AddCareTeamMember");

        g.MapDelete("/care-team/{memberId:guid}", async (Guid studentId, Guid memberId, ICommandHandler<RemoveCareTeamMemberCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemoveCareTeamMemberCommand(studentId, memberId), ct)))
            .WithName("Diagnosis.RemoveCareTeamMember");

        g.MapPost("/care-team/fill-from-teaching", async (Guid studentId, ICommandHandler<FillCareTeamFromTeachingCommand, IReadOnlyList<CareTeamMemberItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new FillCareTeamFromTeachingCommand(studentId), ct)))
            .WithName("Diagnosis.FillCareTeam");

        g.MapGet("/care-team/candidates", async (Guid studentId, [FromQuery] string? search,
                IQueryHandler<SearchCareTeamCandidatesQuery, IReadOnlyList<CareTeamCandidate>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SearchCareTeamCandidatesQuery(studentId, search), ct)))
            .WithName("Diagnosis.CareTeamCandidates");

        g.MapGet("/diagnoses", async (Guid studentId, IQueryHandler<ListStudentDiagnosesQuery, IReadOnlyList<StudentDiagnosisItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListStudentDiagnosesQuery(studentId), ct)))
            .WithName("Diagnosis.ListStudentDiagnoses");

        g.MapGet("/diagnoses/{id:guid}", async (Guid studentId, Guid id, HttpContext http, IQueryHandler<GetStudentDiagnosisQuery, StudentDiagnosisItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetStudentDiagnosisQuery(studentId, id), ct), x => x.Version))
            .WithName("Diagnosis.GetStudentDiagnosis");

        g.MapPost("/diagnoses", async (Guid studentId, [FromBody] RecordRequest body, ICommandHandler<RecordStudentDiagnosisCommand, StudentDiagnosisItem> h,
                CancellationToken ct) =>
                R.Created(await h.HandleAsync(new RecordStudentDiagnosisCommand(studentId, body.Input ?? new StudentDiagnosisInput(Guid.Empty), body.Status), ct),
                    x => $"/api/v1/diagnosis/students/{studentId}/diagnoses/{x.Id}"))
            .WithName("Diagnosis.RecordStudentDiagnosis");

        g.MapPut("/diagnoses/{id:guid}", async (Guid studentId, Guid id, [FromBody] StudentDiagnosisInput body, HttpContext http,
                ICommandHandler<UpdateStudentDiagnosisCommand, StudentDiagnosisItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateStudentDiagnosisCommand(studentId, id, body, IfMatch.Read(http.Request)), ct), x => x.Version))
            .WithName("Diagnosis.UpdateStudentDiagnosis");

        g.MapPost("/diagnoses/{id:guid}/status", async (Guid studentId, Guid id, [FromBody] StatusChangeRequest body,
                ICommandHandler<ChangeDiagnosisStatusCommand, StudentDiagnosisItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ChangeDiagnosisStatusCommand(studentId, id, body.To ?? string.Empty, body.Reason), ct)))
            .WithName("Diagnosis.ChangeStatus");

        g.MapPost("/diagnoses/{id:guid}/primary", async (Guid studentId, Guid id, [FromBody] PrimaryRequest body,
                ICommandHandler<SetPrimaryDiagnosisCommand, StudentDiagnosisItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetPrimaryDiagnosisCommand(studentId, id, body.Primary), ct)))
            .WithName("Diagnosis.SetPrimary");

        g.MapPost("/diagnoses/{id:guid}/reevaluate", async (Guid studentId, Guid id, [FromBody] ReasonRequest body,
                ICommandHandler<ReevaluateDiagnosisCommand, StudentDiagnosisItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ReevaluateDiagnosisCommand(studentId, id, body.Reason), ct)))
            .WithName("Diagnosis.Reevaluate");

        g.MapDelete("/diagnoses/{id:guid}", async (Guid studentId, Guid id, ICommandHandler<DeleteStudentDiagnosisCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteStudentDiagnosisCommand(studentId, id), ct)))
            .WithName("Diagnosis.DeleteStudentDiagnosis");

        g.MapPost("/diagnoses/{id:guid}/attachments", UploadAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxUploadBytes))
            .WithName("Diagnosis.UploadAttachment");

        g.MapGet("/diagnoses/{id:guid}/attachments/{attachmentId:guid}", async (Guid studentId, Guid id, Guid attachmentId, HttpContext http,
                IQueryHandler<GetAttachmentQuery, AttachmentFile> h, CancellationToken ct) =>
            {
                Result<AttachmentFile> result = await h.HandleAsync(new GetAttachmentQuery(studentId, id, attachmentId), ct);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                http.Response.Headers.CacheControl = "private, no-cache";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return TypedResults.Stream(result.Value!.Content, result.Value.ContentType, result.Value.FileName);
            })
            .WithName("Diagnosis.GetAttachment");

        g.MapDelete("/diagnoses/{id:guid}/attachments/{attachmentId:guid}", async (Guid studentId, Guid id, Guid attachmentId,
                ICommandHandler<DeleteAttachmentCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteAttachmentCommand(studentId, id, attachmentId), ct)))
            .WithName("Diagnosis.DeleteAttachment");

        g.MapGet("/disability-profile", async (Guid studentId, IQueryHandler<GetDisabilityProfileQuery, DisabilityProfile> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetDisabilityProfileQuery(studentId), ct)))
            .WithName("Diagnosis.GetDisabilityProfile");

        g.MapPut("/disability-profile", async (Guid studentId, [FromBody] DisabilityProfileInput body, ICommandHandler<SetDisabilityProfileCommand, DisabilityProfile> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetDisabilityProfileCommand(studentId, body), ct)))
            .WithName("Diagnosis.SetDisabilityProfile");

        RouteGroupBuilder reports = app.MapGroup("/api/v1/diagnosis/branches/{branchId:guid}/reports").WithTags("Diagnosis: reports");

        reports.MapGet("/students", async (Guid branchId, [FromQuery] Guid? categoryId, [FromQuery] Guid? diagnosisId, [FromQuery] string? status,
                [FromQuery] bool? primaryOnly, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<DiagnosedStudentsQuery, PageResponse<DiagnosedStudentItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new DiagnosedStudentsQuery(branchId, categoryId, diagnosisId, status, primaryOnly ?? false, page ?? 1, pageSize ?? 50), ct)))
            .RequireBranchPermission(P.RecordsView, "branchId").WithName("Diagnosis.ReportStudents");

        reports.MapGet("/reevaluation-due", async (Guid branchId, [FromQuery] int? withinDays,
                IQueryHandler<ReevaluationDueQuery, IReadOnlyList<DiagnosedStudentItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ReevaluationDueQuery(branchId, withinDays ?? 30), ct)))
            .RequireBranchPermission(P.RecordsView, "branchId").WithName("Diagnosis.ReportReevaluationDue");
    }

    /// <summary>Multipart form: a file field named <c>file</c> and a <c>kind</c> field.</summary>
    private static async Task<IResult> UploadAsync(
        Guid studentId, Guid id, IFormFile? file, [FromForm] string? kind, [FromServices] ICommandHandler<UploadAttachmentCommand, AttachmentItem> handler,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return Result.Failure(DiagnosisErrors.FileType).ToProblem();
        }

        if (file.Length > MaxUploadBytes)
        {
            return Result.Failure(DiagnosisErrors.FileTooLarge).ToProblem();
        }

        // One copy in memory (review finding 10): read straight into the array the command keeps.
        byte[] content = new byte[file.Length];
        await using (Stream stream = file.OpenReadStream())
        {
            await stream.ReadExactlyAsync(content, ct);
        }

        return R.Created(await handler.HandleAsync(new UploadAttachmentCommand(studentId, id, kind ?? "Report", file.FileName, content), ct),
            x => $"/api/v1/diagnosis/students/{studentId}/diagnoses/{id}/attachments/{x.Id}");
    }

    internal sealed record RecordRequest(StudentDiagnosisInput? Input, string? Status);

    internal sealed record StatusChangeRequest(string? To, string? Reason);

    internal sealed record PrimaryRequest(bool Primary);

    internal sealed record ReasonRequest(string? Reason);
}
