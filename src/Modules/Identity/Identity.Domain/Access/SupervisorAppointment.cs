using SharedKernel;

namespace Identity.Domain.Access;

/// <summary>
/// A waiting appointment: this user is to be Supervisor of this branch once a Branch Manager of it approves. It gives no
/// rights, and nothing that reads <see cref="UserRoleAssignment"/> knows of it. Deleted when it is decided or withdrawn; the
/// audit log and the security events keep the history, and <see cref="SupervisorAppointmentDecline"/> the reason of a decline.
/// </summary>
internal sealed class SupervisorAppointment : IAuditable
{
    // EF Core.
    private SupervisorAppointment()
    {
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid AppointedBy { get; private set; }
    public DateTimeOffset AppointedAt { get; private set; }

    public static SupervisorAppointment Create(Guid userId, Guid branchId, Guid appointedBy, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        BranchId = branchId,
        AppointedBy = appointedBy,
        AppointedAt = now,
    };
}
