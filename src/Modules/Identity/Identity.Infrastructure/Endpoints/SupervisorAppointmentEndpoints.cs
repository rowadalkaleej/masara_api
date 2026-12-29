using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Identity.Contracts;
using Identity.Contracts.Access;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Identity.Infrastructure.Endpoints;

/// <summary>Waiting appointments of Supervisors. Deciding goes by who the caller is, the Branch Manager of the branch, so those
/// routes need only a sign-in and the handler answers 404 to anyone else.</summary>
internal sealed class SupervisorAppointmentEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/identity/supervisor-appointments").WithTags("Identity: supervisor appointments");
        g.MapGet("/", async (IQueryHandler<ListAppointmentsToDecideQuery, IReadOnlyList<WaitingAppointment>> h, CancellationToken ct) =>
                EndpointResults.Ok(await h.HandleAsync(new ListAppointmentsToDecideQuery(), ct)))
            .RequireAuthorization().WithName("Identity.ListAppointmentsToDecide");
        g.MapPost("/{id:guid}/approve", async (Guid id, ICommandHandler<ApproveAppointmentCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new ApproveAppointmentCommand(id), ct)))
            .RequireAuthorization().WithName("Identity.ApproveAppointment");
        g.MapPost("/{id:guid}/decline", async (Guid id, [FromBody] DeclineRequest body, ICommandHandler<DeclineAppointmentCommand> h, CancellationToken ct) =>
                EndpointResults.NoContent(await h.HandleAsync(new DeclineAppointmentCommand(id, body.Reason), ct)))
            .RequireAuthorization().WithName("Identity.DeclineAppointment");

        RouteGroupBuilder users = app.MapGroup("/api/v1/identity/users").WithTags("Identity: access");
        users.MapDelete("/{id:guid}/supervisor-appointments/{appointmentId:guid}",
                async (Guid id, Guid appointmentId, ICommandHandler<WithdrawAppointmentCommand> h, CancellationToken ct) =>
                    EndpointResults.NoContent(await h.HandleAsync(new WithdrawAppointmentCommand(id, appointmentId), ct)))
            .RequirePermission(IdentityPermissions.SupervisorsAppoint).WithName("Identity.WithdrawAppointment");
    }

    internal sealed record DeclineRequest(string? Reason);
}
