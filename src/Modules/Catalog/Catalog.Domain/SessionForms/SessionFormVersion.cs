using SharedKernel;

namespace Catalog.Domain.SessionForms;

/// <summary>
/// One published version of a session form. The Draft is the entry itself. The highest number is the latest one. What it asks
/// never changes: only that it reaches the running IEPs can still come later, and is never taken back.
/// </summary>
internal sealed class SessionFormVersion : IAuditable
{
    private SessionFormVersion()
    {
    }

    public Guid SessionFormId { get; private set; }

    /// <summary>1, 2, 3, …</summary>
    public int Number { get; private set; }

    /// <summary>JSON: the questions and the required attachments, as they are in the attributes of the entry.</summary>
    public string Content { get; private set; } = "{}";

    /// <summary>Whether the running IEPs that hold an older version ask this one too.</summary>
    public bool ReachesRunningIeps { get; private set; }

    public DateTimeOffset PublishedAt { get; private set; }

    /// <summary>Null when the system published it.</summary>
    public Guid? PublishedBy { get; private set; }

    /// <summary>When it was applied to the running IEPs after it was published. Null when it reached them at once, or does not.</summary>
    public DateTimeOffset? AppliedAt { get; private set; }

    public Guid? AppliedBy { get; private set; }

    internal static SessionFormVersion Publish(
        Guid sessionFormId, int number, string content, bool reachesRunningIeps, DateTimeOffset now, Guid? by) => new()
    {
        SessionFormId = sessionFormId,
        Number = number,
        Content = content,
        ReachesRunningIeps = reachesRunningIeps,
        PublishedAt = now,
        PublishedBy = by,
    };

    internal void ApplyToRunning(DateTimeOffset now, Guid? by) => (ReachesRunningIeps, AppliedAt, AppliedBy) = (true, now, by);
}
