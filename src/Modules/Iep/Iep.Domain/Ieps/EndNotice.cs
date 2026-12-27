namespace Iep.Domain.Ieps;

/// <summary>The Supervisors and the care team were told that an IEP is near this end date. One row for each date: another one has a notice
/// period of its own. It is kept beside the IEP, so that telling does not change the version somebody is editing.</summary>
internal sealed class EndNotice
{
    private EndNotice()
    {
    }

    public Guid IepId { get; private set; }
    public DateOnly EndDate { get; private set; }
    public DateTimeOffset ToldAt { get; private set; }

    public static EndNotice For(Guid iepId, DateOnly endDate, DateTimeOffset now) => new() { IepId = iepId, EndDate = endDate, ToldAt = now };
}
