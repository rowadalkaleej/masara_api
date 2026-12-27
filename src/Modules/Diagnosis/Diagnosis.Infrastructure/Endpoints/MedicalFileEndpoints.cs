using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The files of the medical diagnoses. A sign-in only on the route; the handlers answer 404 to anyone who may not
/// open them. Nothing deletes a file.</summary>
internal sealed class MedicalFileEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: medical files").RequireAuthorization();

        g.MapPost("/medical-diagnoses/{id:guid}/files", AttachAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(AttachMedicalFileCommand.MaxBytes + 1024 * 1024))
            .WithName("Diagnosis.AttachMedicalFile");

        g.MapGet("/medical-files/{fileId:guid}",
                async (Guid fileId, HttpContext http, ICommandHandler<OpenMedicalFileCommand, MedicalFileContent> h, CancellationToken ct) =>
                    Serve(http, await h.HandleAsync(new OpenMedicalFileCommand(fileId), ct)))
            .WithName("Diagnosis.OpenMedicalFile");

        g.MapGet("/medical-files/{fileId:guid}/openings",
                async (Guid fileId, IQueryHandler<ListMedicalFileOpeningsQuery, IReadOnlyList<MedicalFileOpeningItem>> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new ListMedicalFileOpeningsQuery(fileId), ct)))
            .WithName("Diagnosis.ListMedicalFileOpenings");
    }

    internal static IResult Serve(HttpContext http, Result<MedicalFileContent> result) =>
        result.IsSuccess ? UploadHttp.PrivateFile(http, result.Value!.Content, result.Value.ContentType, result.Value.FileName) : result.ToProblem();

    /// <summary>Multipart form: a file field <c>file</c> and a <c>kind</c> field. One file per request.</summary>
    private static async Task<IResult> AttachAsync(
        Guid id, IFormFile? file, [FromForm] string? kind, [FromServices] ICommandHandler<AttachMedicalFileCommand, MedicalDiagnosisItem> handler,
        CancellationToken ct)
    {
        if (file?.Length > AttachMedicalFileCommand.MaxBytes)
        {
            return Result.Failure(DiagnosisErrors.MedicalFileTooLarge).ToProblem();
        }

        return R.Created(
            await handler.HandleAsync(new AttachMedicalFileCommand(id, kind, file?.FileName, await UploadHttp.ReadAsync(file, ct)), ct),
            // The files are in the order they were attached, and whoever attaches one may open them.
            record => $"/api/v1/diagnosis/medical-files/{record.Files![^1].Id}");
    }
}
