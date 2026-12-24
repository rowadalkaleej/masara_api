using System.Collections.Concurrent;

namespace Conversations.Application.Core.Live;

/// <summary>Who was last said to be writing where, in memory only. It keeps typing cheap, and knows whether there is
/// anything to end when a message is sent.</summary>
internal sealed class TypingState
{
    /// <summary>How long it lasts when it is not said again.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromSeconds(6);

    /// <summary>Said again sooner than this, it is not told again.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<(Guid ConversationId, Guid UserId), DateTimeOffset> told = new();

    /// <summary>Whether to tell the others.</summary>
    public bool Begin(Guid conversationId, Guid userId, DateTimeOffset now)
    {
        if (told.TryGetValue((conversationId, userId), out DateTimeOffset at) && now - at < Pause && now >= at)
        {
            return false;
        }

        told[(conversationId, userId)] = now;
        return true;
    }

    /// <summary>Whether the others still think this user is writing.</summary>
    public bool End(Guid conversationId, Guid userId, DateTimeOffset now) =>
        told.TryRemove((conversationId, userId), out DateTimeOffset at) && now - at < Lasts;

    public void Forget(DateTimeOffset now)
    {
        foreach (KeyValuePair<(Guid, Guid), DateTimeOffset> old in told.Where(t => now - t.Value >= Lasts))
        {
            told.TryRemove(old);
        }
    }
}