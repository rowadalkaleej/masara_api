using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using Diagnosis.Contracts.CareTeam;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The care teams. A sign-in only on the route; the handlers answer 404 to anyone who may not read the student's
/// diagnosis, and 403 to a reader who may not change the team.</summary>
internal sealed class CareTeamEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: care team").RequireAuthorization();

        g.MapGet("/students/{studentId:guid}/care-team", async (Guid studentId, IQueryHandler<GetCareTeamQuery, CareTeamPage> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetCareTeamQuery(studentId), ct)))
            .WithName("Diagnosis.GetCareTeam");

        g.MapGet("/students/{studentId:guid}/care-team/candidates", async (Guid studentId, [FromQuery] string? search, [FromQuery] string? sort,
                IQueryHandler<ListCareTeamCandidatesQuery, IReadOnlyList<CareTeamCandidate>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListCareTeamCandidatesQuery(studentId, search, sort), ct)))
            .WithName("Diagnosis.ListCareTeamCandidates");

        g.MapPost("/students/{studentId:guid}/care-team", async (Guid studentId, [FromBody] AddMemberRequest body,
                ICommandHandler<AddCareTeamMemberCommand, CareTeamPage> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new AddCareTeamMemberCommand(studentId, body.UserId), ct), _ => $"/api/v1/diagnosis/students/{studentId}/care-team"))
            .WithName("Diagnosis.AddCareTeamMember");

        g.MapPost("/students/{studentId:guid}/care-team/{userId:guid}/remove", async (Guid studentId, Guid userId,
                ICommandHandler<RemoveCareTeamMemberCommand, CareTeamPage> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new RemoveCareTeamMemberCommand(studentId, userId), ct)))
            .WithName("Diagnosis.RemoveCareTeamMember");

        g.MapGet("/care-team/my-students", async ([FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListMyCareTeamStudentsQuery, PageResponse<CareTeamStudent>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMyCareTeamStudentsQuery(page ?? 1, pageSize ?? 20), ct)))
            .WithName("Diagnosis.ListMyCareTeamStudents");

        g.MapGet("/care-team/uncovered", async (IQueryHandler<ListUncoveredCareTeamsQuery, IReadOnlyList<UncoveredCareTeam>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListUncoveredCareTeamsQuery(), ct)))
            .WithName("Diagnosis.ListUncoveredCareTeams");
    }

    internal sealed record AddMemberRequest(Guid? UserId);
}
