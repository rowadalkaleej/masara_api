using Conversations.Contracts;
using Identity.Contracts.Sessions;

namespace Conversations.Application.Core.Live;

/// <summary>What a connection's user is told about a change, asked at the moment of sending: whether they are still signed
/// in, and as whom they take part in the conversation now, by the rule every other request goes by.</summary>
internal sealed class LiveReads(
    ILiveConnections connections, ConversationAccess access, PresenceReads presence, IUserSessionState sessions, TimeProvider clock)
{
    /// <summary>Null when this user is not told. Asked in the connection's own request, whose user it is.</summary>
    public async Task<LiveEvent?> EventAsync(LiveConnection connection, LiveChange change, CancellationToken ct) =>
        await EndWithSignInAsync(connection, ct) ? null : change switch
        {
            NoChange => new LiveEvent(LiveEventNames.KeepAlive, new LiveKeepAlive()),
            ConversationChange c => await access.FindAsync(c.ConversationId, ct) is { } found ? c.EventFor(found.Caller) : null,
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

    /// <summary>Closes the connection when its token has expired or its session has ended, and says whether it did.</summary>
    public async Task<bool> EndWithSignInAsync(LiveConnection connection, CancellationToken ct)
    {
        if (clock.GetUtcNow() < connection.SignInEnds && await sessions.IsValidAsync(connection.UserId, connection.SessionId, ct))
        {
            return false;
        }

        connections.Close(connection);
        return true;
    }
}