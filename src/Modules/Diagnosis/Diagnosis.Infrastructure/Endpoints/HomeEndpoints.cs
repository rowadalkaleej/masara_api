using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Diagnosis.Contracts.Home;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The Diagnosis part of the signed-in user's home (role dashboards A4). Any signed-in user: every list is
/// filtered to what the caller may see, and is empty without the matching permission.</summary>
internal sealed class HomeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/diagnosis/home", async (IQueryHandler<GetDiagnosisHomeQuery, DiagnosisHome> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetDiagnosisHomeQuery(), ct)))
            .WithTags("Diagnosis: home")
            .RequireAuthorization()
            .WithName("Diagnosis.Home");
}
