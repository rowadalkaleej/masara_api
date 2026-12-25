using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Diagnosis.Contracts.MedicalDiagnoses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The student's diagnosis page: the medical diagnoses and the facts kept once for the student. A sign-in only on
/// the route; the handlers answer 404 to anyone who may not read the student's diagnosis.</summary>
internal sealed class MedicalDiagnosisEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: medical diagnoses").RequireAuthorization();

        g.MapGet("/students/{studentId:guid}/medical-diagnoses",
                async (Guid studentId, IQueryHandler<GetStudentDiagnosisPageQuery, StudentDiagnosisPage> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new GetStudentDiagnosisPageQuery(studentId), ct)))
            .WithName("Diagnosis.GetStudentDiagnosisPage");

        g.MapPost("/students/{studentId:guid}/medical-diagnoses",
                async (Guid studentId, [FromBody] MedicalDiagnosisInput body,
                    ICommandHandler<AddMedicalDiagnosisCommand, MedicalDiagnosisItem> h, CancellationToken ct) =>
                    R.Created(await h.HandleAsync(new AddMedicalDiagnosisCommand(studentId, body), ct),
                        _ => $"/api/v1/diagnosis/students/{studentId}/medical-diagnoses"))
            .WithName("Diagnosis.AddMedicalDiagnosis");

        g.MapPost("/medical-diagnoses/{id:guid}/no-longer-applies",
                async (Guid id, HttpContext http, ICommandHandler<MarkNoLongerAppliesCommand, MedicalDiagnosisItem> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new MarkNoLongerAppliesCommand(id, IfMatch.Read(http.Request)), ct), d => d.Version))
            .WithName("Diagnosis.MarkNoLongerApplies");

        g.MapPut("/medical-diagnoses/{id:guid}/report-expectation",
                async (Guid id, [FromBody] ReportExpectationRequest body, HttpContext http,
                    ICommandHandler<SetReportExpectationCommand, MedicalDiagnosisItem> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(
                        new SetReportExpectationCommand(id, body.ExpectedOn, body.NotRequired, IfMatch.Read(http.Request)), ct), d => d.Version))
            .WithName("Diagnosis.SetReportExpectation");

        g.MapGet("/students/{studentId:guid}/report-mark",
                async (Guid studentId, IQueryHandler<GetReportMarkQuery, ReportMark> h, CancellationToken ct) =>
                    R.Ok(await h.HandleAsync(new GetReportMarkQuery(studentId), ct)))
            .WithName("Diagnosis.GetReportMark");

        g.MapPut("/students/{studentId:guid}/facts",
                async (Guid studentId, [FromBody] FactsRequest body, HttpContext http,
                    ICommandHandler<SaveStudentFactsCommand, StudentFactsItem> h, CancellationToken ct) =>
                    R.OkWithETag(http, await h.HandleAsync(new SaveStudentFactsCommand(
                        studentId, body.NoorCategory, body.DisabilityCardNumber, body.DisabilityCardExpiry, IfMatch.Read(http.Request)), ct), f => f.Version!.Value))
            .WithName("Diagnosis.SaveStudentFacts");
    }

    internal sealed record ReportExpectationRequest(DateOnly? ExpectedOn, bool? NotRequired);

    internal sealed record FactsRequest(string? NoorCategory, string? DisabilityCardNumber, DateOnly? DisabilityCardExpiry);
}
