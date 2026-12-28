namespace Iep.Domain.Ieps;

/// <summary>Since when an IEP has objectives or sessions of somebody who cannot do them. It goes when there are none any more. It is kept beside the IEP, so that
/// it does not change the version somebody is saving over.</summary>
internal sealed class ReassignmentNotice
{
    private ReassignmentNotice()
    {
    }

    public Guid IepId { get; private set; }

    /// <summary>When it was first found.</summary>
    public DateTimeOffset Since { get; private set; }

    public static ReassignmentNotice For(Guid iepId, DateTimeOffset now) => new() { IepId = iepId, Since = now };
}
