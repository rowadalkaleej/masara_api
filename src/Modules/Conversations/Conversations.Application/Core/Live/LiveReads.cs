using BuildingBlocks;
using Conversations.Contracts;

namespace Conversations.Application.Core.Live;

/// <summary>What a connection's user is told about a change, asked at the moment of sending: as whom they take part in the
/// conversation now, by the rule every other request goes by.</summary>
internal sealed class LiveReads(ConversationAccess access, PresenceReads presence, ICurrentUser currentUser)
{
    /// <summary>Null when this user is not told. Asked in the connection's own request, whose user it is.</summary>
    public async Task<LiveEvent?> EventAsync(LiveChange change, CancellationToken ct) =>
        change switch
        {
            NoChange => new LiveEvent(LiveEventNames.KeepAlive, new LiveKeepAlive()),
            ConversationChange c => await access.FindAsync(c.ConversationId, ct) is { } found ? c.EventFor(found.Caller)
                : c.OnLeaving is { } left && left.UserId == currentUser.UserId ? left.Event
                : null,
            ReachChange r => currentUser.UserId is { } me && r.Before.Contains(me) ? r.Gone
                : r.Gained is not null && await access.FindAsync(r.ConversationId, ct) is not null ? r.Gained
                : null,
            PresenceChange p => await PresenceAsync(p, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
        };

    private async Task<LiveEvent?> PresenceAsync(PresenceChange change, CancellationToken ct)
    {
        foreach (Guid id in change.ConversationIds)
        {
            if (await access.FindAsync(id, ct) is var (conversation, caller)
                && (await presence.SeenByAsync(conversation, caller, ct))?.SingleOrDefault(p => p.UserId == change.UserId) is { } seen)
            {
                return new LiveEvent(LiveEventNames.Presence, seen);
            }
        }

        return null;
    }
}
