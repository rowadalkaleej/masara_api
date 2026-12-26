using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Diagnosis.Contracts.EducationalDiagnoses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The re-diagnosis of a student. A sign-in only on the routes; the handlers answer 404 to anyone who does not read the
/// student's diagnosis, and 403 to a reader who is no Supervisor of the student.</summary>
internal sealed class ReDiagnosisEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis/students/{studentId:guid}")
            .WithTags("Diagnosis: educational diagnoses").RequireAuthorization();

        g.MapGet("/re-diagnosis-options", async (Guid studentId, IQueryHandler<GetReDiagnosisOptionsQuery, ReDiagnosisOptions> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetReDiagnosisOptionsQuery(studentId), ct)))
            .WithName("Diagnosis.GetReDiagnosisOptions");

        g.MapPost("/re-diagnoses", async (Guid studentId, [FromBody] StartRequest body, HttpContext http,
                ICommandHandler<StartReDiagnosisCommand, EducationalDiagnosisItem> h, CancellationToken ct) =>
                R.CreatedWithETag(http, await h.HandleAsync(new StartReDiagnosisCommand(studentId, body.UseNewVersionOf), ct),
                    d => d.Version, d => $"/api/v1/diagnosis/educational-diagnoses/{d.Id}"))
            .WithName("Diagnosis.StartReDiagnosis");

        g.MapPut("/re-diagnosis-due-date", async (Guid studentId, [FromBody] DueDateRequest body, HttpContext http,
                ICommandHandler<SetReDiagnosisDueDateCommand, ReDiagnosisPlan> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetReDiagnosisDueDateCommand(studentId, body.DueOn, IfMatch.Read(http.Request)), ct), d => d.Version!.Value))
            .WithName("Diagnosis.SetReDiagnosisDueDate");
    }

    internal sealed record StartRequest(IReadOnlyList<Guid>? UseNewVersionOf);

    internal sealed record DueDateRequest(DateOnly? DueOn);
}
