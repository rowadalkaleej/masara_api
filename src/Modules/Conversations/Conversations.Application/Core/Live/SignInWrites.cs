using Identity.Contracts.Parents;
using Identity.Contracts.Sessions;

namespace Conversations.Application.Core.Live;

/// <summary>Ends live connections with the sign-in they were opened with, and those of guardians while the Guardian portal is
/// closed.</summary>
internal sealed class SignInWrites(
    ILiveConnections connections, IUserSessionState sessions, PortalReads portal, IOnlyGuardians onlyGuardians, TimeProvider clock)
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

    /// <summary>Closes those of whoever is only a guardian while the portal is closed. Asked once for all connections. Until then nobody is
    /// told anything as a guardian: that is asked for each change.</summary>
    public async Task EndWithPortalAsync(CancellationToken ct)
    {
        IReadOnlyList<LiveConnection> open = connections.All;
        if (open.Count == 0 || !await portal.IsClosedAsync(ct))
        {
            return;
        }

        IReadOnlySet<Guid> keptOut = await onlyGuardians.AmongAsync(open.Select(c => c.UserId), ct);
        foreach (LiveConnection connection in open.Where(c => keptOut.Contains(c.UserId)))
        {
            connections.Close(connection);
        }
    }
}
