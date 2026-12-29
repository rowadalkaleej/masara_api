using SharedKernel;

namespace Identity.Domain.Access;

/// <summary>That the appointment of a Supervisor was declined, by whom and why. It is all that stays of the appointment, whose id is its key, so
/// the audit log shows the two together. Administrators read the reason there.</summary>
internal sealed class SupervisorAppointmentDecline : IAuditable
{
    public const int ReasonMaxLength = 1000;

    // EF Core.
    private SupervisorAppointmentDecline()
    {
    }

    public Guid AppointmentId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid BranchId { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid DeclinedBy { get; private set; }
    public DateTimeOffset DeclinedAt { get; private set; }

    public static SupervisorAppointmentDecline Of(SupervisorAppointment appointment, string reason, Guid by, DateTimeOffset now) => new()
    {
        AppointmentId = appointment.Id,
        UserId = appointment.UserId,
        BranchId = appointment.BranchId,
        Reason = reason,
        DeclinedBy = by,
        DeclinedAt = now,
    };
}
