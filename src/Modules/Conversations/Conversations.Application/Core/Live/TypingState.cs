using System.Collections.Concurrent;
using Conversations.Infrastructure;

namespace Conversations.Application.Core.Live;

/// <summary>Who was last said to be writing where, in memory only. It keeps typing cheap, and knows whether there is
/// anything to end when a message is sent.</summary>
internal sealed class TypingState : ISharedByHost
{
    /// <summary>How long it lasts when it is not said again.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromSeconds(6);

    /// <summary>Said again sooner than this, it is not told again.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<(Guid ConversationId, Guid UserId), (Guid ParticipantId, DateTimeOffset At)> told = new();

    /// <summary>Whether it was told so short a time ago that it is not told again. Only somebody who was allowed to write
    /// then is here at all.</summary>
    public bool IsJustTold(Guid conversationId, Guid userId, DateTimeOffset now) =>
        told.TryGetValue((conversationId, userId), out (Guid ParticipantId, DateTimeOffset At) last) && now - last.At < Pause && now >= last.At;

    /// <summary>Whether to tell the others. Called only for a user who may write in the conversation.</summary>
    public bool Begin(Guid conversationId, Guid participantId, Guid userId, DateTimeOffset now)
    {
        if (IsJustTold(conversationId, userId, now))
        {
            return false;
        }

        told[(conversationId, userId)] = (participantId, now);
        return true;
    }

    /// <summary>Whether the others still think this user is writing.</summary>
    public bool End(Guid conversationId, Guid userId, DateTimeOffset now) =>
        told.TryRemove((conversationId, userId), out (Guid ParticipantId, DateTimeOffset At) last) && now - last.At < Lasts;

    /// <summary>Whether the others think that somebody of this participant is writing.</summary>
    public bool IsAnyoneTyping(Guid conversationId, Guid participantId, DateTimeOffset now) =>
        told.Any(t => t.Key.ConversationId == conversationId && t.Value.ParticipantId == participantId && now - t.Value.At < Lasts);

    /// <summary>Nobody is writing there any more, and whoever says so again is asked who they are.</summary>
    public void Forget(Guid conversationId)
    {
        foreach ((Guid ConversationId, Guid UserId) there in told.Keys.Where(k => k.ConversationId == conversationId))
        {
            told.TryRemove(there, out _);
        }
    }

    public void Forget(DateTimeOffset now)
    {
        foreach (KeyValuePair<(Guid, Guid), (Guid ParticipantId, DateTimeOffset At)> old in told.Where(t => now - t.Value.At >= Lasts))
        {
            told.TryRemove(old);
        }
    }
}
