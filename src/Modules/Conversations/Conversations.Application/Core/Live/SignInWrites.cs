using Identity.Contracts.Sessions;

namespace Conversations.Application.Core.Live;

/// <summary>Ends live connections with the sign-in they were opened with.</summary>
internal sealed class SignInWrites(ILiveConnections connections, IUserSessionState sessions, TimeProvider clock)
{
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
