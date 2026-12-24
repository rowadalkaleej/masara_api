namespace Conversations.Domain.Core;

/// <summary>When a user whose presence others may see last had a live connection. Nobody else is written down.</summary>
internal sealed class LastSeen
{
    private LastSeen()
    {
    }

    public Guid UserId { get; private set; }
    public DateTimeOffset At { get; private set; }
}
