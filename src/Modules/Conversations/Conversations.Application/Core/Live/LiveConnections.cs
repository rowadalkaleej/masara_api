using Conversations.Contracts;
using Conversations.Infrastructure;
using Microsoft.Extensions.Hosting;

namespace Conversations.Application.Core.Live;

/// <summary>
/// The open live connections, and the way changes reach them. The one implementation keeps them in the memory of this
/// process: right for the single API host there is. With a second host a change would reach only the connections of the
/// host it was made on; this interface is what an implementation shared between hosts replaces.
/// </summary>
internal interface ILiveConnections
{
    IReadOnlyList<LiveConnection> All { get; }

    /// <summary>The users who are online without the others having been told.</summary>
    IReadOnlyList<Guid> Unannounced { get; }

    /// <summary>The users who went offline, until <see cref="Forget"/>.</summary>
    IReadOnlyList<Guid> Gone { get; }

    void Open(LiveConnection connection);

    void Close(LiveConnection connection);

    /// <summary>Whether the user has an open connection, or had one a moment ago: a page that is loaded again is not an
    /// absence.</summary>
    bool IsOnline(Guid userId);

    /// <summary>When the last connection of a user without an open one ended. Null when there is one, and once the user is
    /// forgotten.</summary>
    DateTimeOffset? LastClosedAt(Guid userId);

    /// <summary>The others have been told that the user is online.</summary>
    void Announced(Guid userId);

    /// <summary>The others are about to be told that the user is gone: if they come back, that has to be told too. Gives when
    /// their last connection ended, or null when they are back already.</summary>
    DateTimeOffset? Leave(Guid userId);

    /// <summary>Everything about the user's absence is done. Does nothing when they are back.</summary>
    void Forget(Guid userId);

    /// <summary>Hands the change to every connection of these users, and waits for none of them.</summary>
    void Send(IEnumerable<Guid> userIds, LiveChange change);
}

internal sealed class LiveConnections : ILiveConnections, ISharedByHost
{
    /// <summary>One more closes the oldest.</summary>
    public const int MaxPerUser = 10;

    /// <summary>How long a user stays online after their last connection.</summary>
    private static readonly TimeSpan StaysOnline = TimeSpan.FromSeconds(30);

    private readonly Lock gate = new();
    private readonly TimeProvider clock;
    private readonly Dictionary<Guid, Connected> users = [];
    private bool isStopping;

    // Before the host waits for its requests to end: these end only when told to.
    public LiveConnections(IHostApplicationLifetime lifetime, TimeProvider clock)
    {
        this.clock = clock;
        lifetime.ApplicationStopping.Register(CloseAll);
    }

    public IReadOnlyList<LiveConnection> All
    {
        get
        {
            lock (gate)
            {
                return [.. users.Values.SelectMany(u => u.Open)];
            }
        }
    }

    public IReadOnlyList<Guid> Unannounced
    {
        get
        {
            lock (gate)
            {
                return [.. users.Where(u => !u.Value.IsAnnounced && IsOnlineNow(u.Key)).Select(u => u.Key)];
            }
        }
    }

    public IReadOnlyList<Guid> Gone
    {
        get
        {
            lock (gate)
            {
                return [.. users.Keys.Where(u => !IsOnlineNow(u))];
            }
        }
    }

    public void Open(LiveConnection connection)
    {
        LiveConnection? oldest = null;
        connection.SeenLookedAt = clock.GetUtcNow();
        lock (gate)
        {
            if (isStopping)
            {
                connection.Close();
                return;
            }

            if (!users.TryGetValue(connection.UserId, out Connected? user))
            {
                users[connection.UserId] = user = new Connected();
            }

            // Offline by now to whoever looked, also when the others have not been told yet.
            if (!IsOnlineNow(connection.UserId))
            {
                user.IsAnnounced = false;
            }

            user.ClosedAt = null;
            user.Open.Add(connection);
            if (user.Open.Count > MaxPerUser)
            {
                oldest = user.Open[0];
                user.Open.RemoveAt(0);
            }
        }

        oldest?.Close(toldReason: LiveClosedReasons.TooManyConnections);
    }

    public void Close(LiveConnection connection) => Close(connection, isStuck: false);

    public bool IsOnline(Guid userId)
    {
        lock (gate)
        {
            return IsOnlineNow(userId);
        }
    }

    public DateTimeOffset? LastClosedAt(Guid userId)
    {
        lock (gate)
        {
            return users.GetValueOrDefault(userId)?.ClosedAt;
        }
    }

    public void Announced(Guid userId)
    {
        lock (gate)
        {
            if (users.TryGetValue(userId, out Connected? user) && IsOnlineNow(userId))
            {
                user.IsAnnounced = true;
            }
        }
    }

    public DateTimeOffset? Leave(Guid userId)
    {
        lock (gate)
        {
            if (!users.TryGetValue(userId, out Connected? user) || IsOnlineNow(userId))
            {
                return null;
            }

            user.IsAnnounced = false;
            return user.ClosedAt;
        }
    }

    public void Forget(Guid userId)
    {
        lock (gate)
        {
            if (!IsOnlineNow(userId))
            {
                users.Remove(userId);
            }
        }
    }

    public void Send(IEnumerable<Guid> userIds, LiveChange change)
    {
        LiveConnection[] theirs;
        lock (gate)
        {
            theirs = [.. userIds.Distinct().SelectMany(u => users.GetValueOrDefault(u)?.Open ?? [])];
        }

        foreach (LiveConnection connection in theirs)
        {
            if (!connection.TryAdd(change))
            {
                Close(connection, isStuck: true);
            }
        }
    }

    private void Close(LiveConnection connection, bool isStuck)
    {
        lock (gate)
        {
            if (users.TryGetValue(connection.UserId, out Connected? user) && user.Open.Remove(connection) && user.Open.Count == 0)
            {
                user.ClosedAt = clock.GetUtcNow();
            }
        }

        connection.Close(isStuck);
    }

    private bool IsOnlineNow(Guid userId) =>
        users.TryGetValue(userId, out Connected? user) && (user.ClosedAt is not { } at || clock.GetUtcNow() - at < StaysOnline);

    private void CloseAll()
    {
        lock (gate)
        {
            isStopping = true;
        }

        foreach (LiveConnection connection in All)
        {
            Close(connection);
        }
    }

    private sealed class Connected
    {
        /// <summary>The oldest first.</summary>
        public List<LiveConnection> Open { get; } = [];

        /// <summary>When the last of them ended; null while there is one.</summary>
        public DateTimeOffset? ClosedAt { get; set; }

        /// <summary>Whether the others have been told that they are online. Set only once that succeeded.</summary>
        public bool IsAnnounced { get; set; }
    }
}
