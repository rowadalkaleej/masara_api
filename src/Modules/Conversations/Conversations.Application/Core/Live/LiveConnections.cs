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

    /// <summary>Whether the user was offline until now.</summary>
    bool Open(LiveConnection connection);

    void Close(LiveConnection connection);

    /// <summary>Whether the user has an open connection, or had one a moment ago: a page that is loaded again is not an
    /// absence.</summary>
    bool IsOnline(Guid userId);

    /// <summary>When the last connection of a user without an open one ended. Null when there is one, and once
    /// <see cref="TakeGone"/> gave the user.</summary>
    DateTimeOffset? LastClosedAt(Guid userId);

    /// <summary>The users who went offline, each given once.</summary>
    IReadOnlyList<Guid> TakeGone();

    /// <summary>Hands the change to every connection of these users, and waits for none of them.</summary>
    void Send(IEnumerable<Guid> userIds, LiveChange change);
}

internal sealed class LiveConnections : ILiveConnections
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

    public bool Open(LiveConnection connection)
    {
        LiveConnection? oldest = null;
        bool cameOnline;
        lock (gate)
        {
            if (isStopping)
            {
                connection.Close();
                return false;
            }

            cameOnline = !IsOnlineNow(connection.UserId);
            if (!users.TryGetValue(connection.UserId, out Connected? user))
            {
                users[connection.UserId] = user = new Connected();
            }

            user.ClosedAt = null;
            user.Open.Add(connection);
            if (user.Open.Count > MaxPerUser)
            {
                oldest = user.Open[0];
                user.Open.RemoveAt(0);
            }
        }

        oldest?.Close();
        return cameOnline;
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

    public IReadOnlyList<Guid> TakeGone()
    {
        lock (gate)
        {
            Guid[] gone = [.. users.Keys.Where(u => !IsOnlineNow(u))];
            foreach (Guid userId in gone)
            {
                users.Remove(userId);
            }

            return gone;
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
    }
}
