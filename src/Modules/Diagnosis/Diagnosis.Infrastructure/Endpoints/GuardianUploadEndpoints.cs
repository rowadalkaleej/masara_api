using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Diagnosis.Contracts.MedicalDiagnoses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The medical reports guardians send. A sign-in only on the route; the handlers answer 404 to a guardian for a
/// student who is not their child, and to staff who do not read the student's diagnosis.</summary>
internal sealed class GuardianUploadEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: guardian uploads").RequireAuthorization();

        g.MapGet("/my-children/{studentId:guid}/report-uploads",
                async (Guid studentId, IQueryHandler<ListMyGuardianUploadsQuery, IReadOnlyList<GuardianUploadItem>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListMyGuardianUploadsQuery(studentId), ct)))
            .WithName("Diagnosis.ListMyGuardianUploads");

        // Multipart form: a file field "file". One file per request.
        g.MapPost("/my-children/{studentId:guid}/report-uploads",
                async (Guid studentId, IFormFile? file, [FromServices] ICommandHandler<SendGuardianUploadCommand, GuardianUploadItem> h, CancellationToken ct) =>
                    R.Created(await h.HandleAsync(new SendGuardianUploadCommand(studentId, file?.FileName, await UploadHttp.ReadAsync(file, ct)), ct),
                        _ => $"/api/v1/diagnosis/my-children/{studentId}/report-uploads"))
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(AttachMedicalFileCommand.MaxBytes + 1024 * 1024))
            .WithName("Diagnosis.SendGuardianUpload");

        g.MapGet("/students/{studentId:guid}/report-uploads",
                async (Guid studentId, IQueryHandler<ListWaitingUploadsQuery, IReadOnlyList<WaitingUploadItem>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListWaitingUploadsQuery(studentId), ct)))
            .WithName("Diagnosis.ListWaitingUploads");

        g.MapGet("/report-uploads/{id:guid}/file",
                async (Guid id, HttpContext http, ICommandHandler<OpenGuardianUploadCommand, MedicalFileContent> h, CancellationToken ct) =>
                    MedicalFileEndpoints.Serve(http, await h.HandleAsync(new OpenGuardianUploadCommand(id), ct)))
            .WithName("Diagnosis.OpenGuardianUpload");

        g.MapPost("/report-uploads/{id:guid}/accept",
                async (Guid id, [FromBody] AcceptRequest body, HttpContext http,
                    ICommandHandler<AcceptGuardianUploadCommand, MedicalDiagnosisItem> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new AcceptGuardianUploadCommand(
                        id, body.Kind, body.MedicalDiagnosisId, body.NewMedicalDiagnosis, IfMatch.Read(http.Request)), ct), d => d.Version))
            .WithName("Diagnosis.AcceptGuardianUpload");
    }

    internal sealed record AcceptRequest(string? Kind, Guid? MedicalDiagnosisId, MedicalDiagnosisInput? NewMedicalDiagnosis);
}
