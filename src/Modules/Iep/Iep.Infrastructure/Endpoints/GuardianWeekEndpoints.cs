using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Schedules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The approved week of a child, for their guardians. A sign-in only on the route, as in <see cref="GuardianIepEndpoints"/>: the handler answers 404 to
/// anyone who is not the child's guardian.</summary>
internal sealed class GuardianWeekEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/my-children").WithTags("Iep: guardian's view").RequireAuthorization();

        g.MapGet("/next-sessions", async (IQueryHandler<ListGuardianNextSessionsQuery, IReadOnlyList<GuardianNextSession>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGuardianNextSessionsQuery(), ct)))
            .WithName("Iep.ListGuardianNextSessions");

        g.MapGet("/{studentId:guid}/week", async (Guid studentId, [FromQuery] DateOnly? week, IQueryHandler<GetGuardianWeekQuery, GuardianWeek> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetGuardianWeekQuery(studentId, week), ct)))
            .WithName("Iep.GetGuardianWeek");
    }
}
