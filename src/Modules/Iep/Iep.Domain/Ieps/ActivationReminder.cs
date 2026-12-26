namespace Iep.Domain.Ieps;

/// <summary>The Supervisors were reminded that the "activate by" date of a Draft IEP is near. One row for each IEP, because its date
/// never changes. It is kept beside the IEP, so that a reminder does not change the version somebody is editing.</summary>
internal sealed class ActivationReminder
{
    /// <summary>From the reminder to the "activate by" date.</summary>
    public const int DaysBefore = 3;

    private ActivationReminder()
    {
    }

    public Guid IepId { get; private set; }
    public DateTimeOffset RemindedAt { get; private set; }

    public static ActivationReminder For(Guid iepId, DateTimeOffset now) => new() { IepId = iepId, RemindedAt = now };
}
