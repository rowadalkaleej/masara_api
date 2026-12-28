using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Iep.Contracts;
using Iep.Contracts.Schedules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The sessions of a branch that need rescheduling, for its Supervisors alone. They only read here. What a Supervisor decides is a change of the session
/// as any other: a substitute, another planned date, or Not held (<see cref="IepSessionEndpoints"/>).</summary>
internal sealed class ReschedulingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/branches/{branchId:guid}/class-schedule/to-reschedule").WithTags("Iep: Class Schedule")
            .RequireBranchPermission(IepPermissions.ClassSchedulesManage);

        g.MapGet("/", async (Guid branchId, IQueryHandler<ListSessionsToRescheduleQuery, IReadOnlyList<ReschedulingItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListSessionsToRescheduleQuery(branchId), ct)))
            .WithName("Iep.ListSessionsToReschedule");

        g.MapGet("/{sessionId:guid}", async (Guid branchId, Guid sessionId, [FromQuery] DateOnly? week, [FromQuery] Guid? holderId,
                IQueryHandler<GetReschedulingChoiceQuery, ReschedulingChoice> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetReschedulingChoiceQuery(branchId, sessionId, week, holderId), ct)))
            .WithName("Iep.GetReschedulingChoice");
    }
}
