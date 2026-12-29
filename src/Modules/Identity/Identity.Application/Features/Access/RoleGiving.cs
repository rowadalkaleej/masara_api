using BuildingBlocks.Outbox;
using Identity.Contracts.Access;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Domain.SecurityEvents;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SecurityEvents;

namespace Identity.Application.Features.Access;

internal static class RoleGiving
{
    /// <summary>Gives the role, or makes the waiting appointment when it is that of the Supervisor. The caller has checked it, and saves.</summary>
    /// <param name="branchId">Null for a role of the whole organization.</param>
    public static GivenRole Give(
        IdentityModuleDbContext db, SecurityEventWriter events, Guid userId, Role role, Guid? branchId, Guid? by, DateTimeOffset now)
    {
        if (role.IsSpecialEducationSupervisor)
        {
            var appointment = SupervisorAppointment.Create(userId, branchId!.Value, by ?? Guid.Empty, now);
            db.SupervisorAppointments.Add(appointment);
            events.Record(SecurityEventType.SupervisorAppointmentMade, userId, ScopeType.Branch, branchId);
            db.Outbox().Enqueue(new SupervisorAppointmentMade(
                Guid.CreateVersion7(), now, appointment.Id, userId, appointment.BranchId, appointment.AppointedBy));
            return new GivenRole(appointment.Id, IsWaiting: true);
        }

        var assignment = UserRoleAssignment.Create(userId, role.Id, role.Level, branchId, by, now);
        db.Assignments.Add(assignment);
        events.Record(SecurityEventType.RoleAssigned, userId, role.Level, branchId, new { roleId = role.Id });
        return new GivenRole(assignment.Id, IsWaiting: false);
    }
}
