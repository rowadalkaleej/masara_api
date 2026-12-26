using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Diagnosis.Contracts.GuardianView;
using Diagnosis.Contracts.MedicalDiagnoses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>What a guardian sees of their child's diagnosis, and what the Supervisors hide from it. A sign-in only on the
/// route; the handlers answer 404 to anyone who is not the child's guardian, and to staff who do not read the student's
/// diagnosis.</summary>
internal sealed class GuardianViewEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: guardian's view").RequireAuthorization();

        g.MapGet("/my-children/{studentId:guid}/diagnosis",
                async (Guid studentId, IQueryHandler<GetGuardianDiagnosisPageQuery, GuardianDiagnosisPage> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new GetGuardianDiagnosisPageQuery(studentId), ct)))
            .WithName("Diagnosis.GetGuardianDiagnosisPage");

        g.MapGet("/my-children/{studentId:guid}/medical-files/{fileId:guid}",
                async (Guid studentId, Guid fileId, HttpContext http, ICommandHandler<OpenGuardianMedicalFileCommand, MedicalFileContent> h, CancellationToken ct) =>
                    MedicalFileEndpoints.Serve(http, await h.HandleAsync(new OpenGuardianMedicalFileCommand(studentId, fileId), ct)))
            .WithName("Diagnosis.OpenGuardianMedicalFile");

        g.MapGet("/my-children/{studentId:guid}/educational-diagnoses/{id:guid}",
                async (Guid studentId, Guid id, IQueryHandler<GetGuardianDiagnosisQuery, GuardianDiagnosis> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new GetGuardianDiagnosisQuery(studentId, id), ct)))
            .WithName("Diagnosis.GetGuardianDiagnosis");

        MapVisibility(g, "medical-diagnoses", DiagnosisPart.MedicalDiagnosis);
        MapVisibility(g, "medical-files", DiagnosisPart.MedicalFile);
        MapVisibility(g, "educational-diagnoses", DiagnosisPart.EducationalDiagnosis);
        MapVisibility(g, "sections", DiagnosisPart.Section);
    }

    private static void MapVisibility(RouteGroupBuilder g, string parts, DiagnosisPart part) =>
        g.MapPut($"/{parts}/{{id:guid}}/guardian-visibility",
                async (Guid id, [FromBody] VisibilityRequest body, ICommandHandler<SetGuardianVisibilityCommand> h, CancellationToken ct) =>
                {
                    Result result = await h.HandleAsync(new SetGuardianVisibilityCommand(part, id, body.IsHidden), ct);
                    return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
                })
            .WithName($"Diagnosis.SetGuardianVisibilityOf{part}");

    internal sealed record VisibilityRequest(bool? IsHidden);
}
