using Configuration.Contracts.Settings;

namespace Conversations.Application.Core;

/// <summary>Whether the Guardian portal is closed.</summary>
internal sealed class PortalReads(IGuardianPortal guardianPortal)
{
    private bool? known;

    /// <summary>For the rest of this scope. One change is told on many connections, each in a scope of its own: whoever hands it to them has
    /// asked for all.</summary>
    public void Know(bool isClosed) => known = isClosed;

    public async Task<bool> IsClosedAsync(CancellationToken ct) => known ?? await guardianPortal.IsClosedAsync(ct);
}
