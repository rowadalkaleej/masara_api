namespace Iep.Domain.Sessions;

/// <summary>Who holds a session and the Supervisors were told that it was left open too long. One row for each run: one that is started again after its start
/// was undone can be told again. It is kept beside the session, so that telling does not change the version somebody is saving over.</summary>
internal sealed class LeftOpenNotice
{
    private LeftOpenNotice()
    {
    }

    public Guid SessionId { get; private set; }

    /// <summary>As the session has it: when this run began.</summary>
    public DateTimeOffset RunningSince { get; private set; }
    public DateTimeOffset ToldAt { get; private set; }

    /// <param name="session">One that is open.</param>
    public static LeftOpenNotice For(Session session, DateTimeOffset now) =>
        new() { SessionId = session.Id, RunningSince = session.RunningSince!.Value, ToldAt = now };
}
