using System.Globalization;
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

/// <summary>The educational diagnosis a referral started: its consent on file and the guardian choice. A sign-in only on
/// the route; the handlers answer 404 to anyone who does not read the student's diagnosis, and 403 to a reader who changes
/// something without supervising the student.</summary>
internal sealed class EducationalDiagnosisEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/diagnosis/students/{studentId:guid}/educational-diagnoses",
                async (Guid studentId, IQueryHandler<ListEducationalDiagnosesQuery, IReadOnlyList<EducationalDiagnosisSummary>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListEducationalDiagnosesQuery(studentId), ct)))
            .WithTags("Diagnosis: educational diagnoses").RequireAuthorization().WithName("Diagnosis.ListEducationalDiagnoses");

        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis/educational-diagnoses/{id:guid}")
            .WithTags("Diagnosis: educational diagnoses").RequireAuthorization();

        g.MapGet("/", async (Guid id, HttpContext http, IQueryHandler<GetEducationalDiagnosisQuery, EducationalDiagnosisItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetEducationalDiagnosisQuery(id), ct), d => d.Version))
            .WithName("Diagnosis.GetEducationalDiagnosis");

        g.MapPut("/tell-guardian", async (Guid id, [FromBody] TellGuardianRequest body, HttpContext http,
                ICommandHandler<ChooseTellGuardianCommand, EducationalDiagnosisItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChooseTellGuardianCommand(id, body.TellGuardian, IfMatch.Read(http.Request)), ct), d => d.Version))
            .WithName("Diagnosis.ChooseTellGuardian");

        g.MapPut("/weak-point-line", async (Guid id, [FromBody] WeakPointLineRequest body, HttpContext http,
                ICommandHandler<SetWeakPointLineCommand, EducationalDiagnosisItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetWeakPointLineCommand(id, body.Line, IfMatch.Read(http.Request)), ct), d => d.Version))
            .WithName("Diagnosis.SetWeakPointLine");

        g.MapPost("/cancel", async (Guid id, [FromBody] CancelRequest body, HttpContext http,
                ICommandHandler<CancelEducationalDiagnosisCommand, EducationalDiagnosisItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new CancelEducationalDiagnosisCommand(id, body.Reason, IfMatch.Read(http.Request)), ct), d => d.Version))
            .WithName("Diagnosis.CancelEducationalDiagnosis");

        g.MapGet("/review", async (Guid id, HttpContext http, IQueryHandler<GetDiagnosisReviewQuery, DiagnosisReview> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetDiagnosisReviewQuery(id), ct), r => r.Version))
            .WithName("Diagnosis.GetDiagnosisReview");

        g.MapPost("/approve", async (Guid id, [FromBody] ApprovalRequest body, HttpContext http,
                ICommandHandler<ApproveEducationalDiagnosisCommand, EducationalDiagnosisItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ApproveEducationalDiagnosisCommand(
                    id, body.CategoryId, body.Degree, body.Recommendations, body.Outcome, body.ReviewDate, body.Decisions, IfMatch.Read(http.Request)), ct), d => d.Version))
            .WithName("Diagnosis.ApproveEducationalDiagnosis");

        g.MapPut("/consent", SaveConsentAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(SaveConsentCommand.MaxBytes + 1024 * 1024))
            .WithName("Diagnosis.SaveConsent");

        g.MapGet("/consents/{consentId:guid}/file", async (Guid id, Guid consentId, HttpContext http,
                ICommandHandler<OpenConsentFileCommand, ConsentFile> h, CancellationToken ct) =>
            {
                Result<ConsentFile> result = await h.HandleAsync(new OpenConsentFileCommand(id, consentId), ct);
                return result.IsSuccess ? UploadHttp.PrivateFile(http, result.Value!.Content, result.Value.ContentType, result.Value.FileName) : result.ToProblem();
            })
            .WithName("Diagnosis.OpenConsentFile");

        g.MapGet("/consents/{consentId:guid}/openings", async (Guid id, Guid consentId,
                IQueryHandler<ListConsentOpeningsQuery, IReadOnlyList<MedicalFileOpeningItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListConsentOpeningsQuery(id, consentId), ct)))
            .WithName("Diagnosis.ListConsentOpenings");
    }

    /// <summary>Multipart form: a file field <c>file</c> and a <c>consentDate</c> field (<c>yyyy-MM-dd</c>).</summary>
    private static async Task<IResult> SaveConsentAsync(
        Guid id, HttpContext http, IFormFile? file, [FromForm] string? consentDate, [FromServices] ICommandHandler<SaveConsentCommand, EducationalDiagnosisItem> handler,
        CancellationToken ct)
    {
        if (file?.Length > SaveConsentCommand.MaxBytes)
        {
            return Result.Failure(DiagnosisErrors.ConsentFileTooLarge).ToProblem();
        }

        byte[] content = await UploadHttp.ReadAsync(file, ct);
        DateOnly? date = DateOnly.TryParseExact(consentDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed) ? parsed : null;
        return R.OkWithETag(http,
            await handler.HandleAsync(new SaveConsentCommand(id, date, file?.FileName, content, IfMatch.Read(http.Request)), ct), d => d.Version);
    }

    internal sealed record TellGuardianRequest(bool? TellGuardian);

    internal sealed record WeakPointLineRequest(decimal? Line);

    internal sealed record CancelRequest(string? Reason);

    internal sealed record ApprovalRequest(
        Guid? CategoryId, string? Degree, string? Recommendations, string? Outcome, DateOnly? ReviewDate, IReadOnlyList<DecisionInput>? Decisions);
}
