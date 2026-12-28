using System.Runtime.CompilerServices;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Conversations.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Conversations.Application.Core.Live;

/// <summary>Sends a connection what it is told, for as long as it is open. Every question to the database is asked in a
/// scope of its own, closed before the event is sent: a connection that waits holds nothing.</summary>
internal sealed partial class OpenLiveConnectionHandler(
    ILiveConnections connections, IServiceScopeFactory scopes, ICurrentUser currentUser, IConfiguration configuration, TimeProvider clock,
    ILogger<OpenLiveConnectionHandler> logger)
    : IQueryHandler<OpenLiveConnectionQuery, IAsyncEnumerable<LiveEvent>>
{
    /// <summary>Well inside the 20 seconds after which a silent connection may be taken for dead. The setting is for a
    /// proxy that gives up sooner.</summary>
    private const int DefaultKeepAliveSeconds = 15;

    private readonly int keepAliveSeconds =
        int.TryParse(configuration["Conversations:Live:KeepAliveSeconds"], out int seconds) && seconds is > 0 and <= DefaultKeepAliveSeconds
            ? seconds
            : DefaultKeepAliveSeconds;

    public Task<Result<IAsyncEnumerable<LiveEvent>>> HandleAsync(OpenLiveConnectionQuery query, CancellationToken ct = default) =>
        Task.FromResult(Result.Success(EventsAsync(
            new LiveConnection(currentUser.UserId ?? Guid.Empty, currentUser.SessionId ?? Guid.Empty, query.SignInEnds, query.Abort), ct)));

    private async IAsyncEnumerable<LiveEvent> EventsAsync(LiveConnection connection, [EnumeratorCancellation] CancellationToken ct)
    {
        Task? announcing = null;
        try
        {
            // Whatever is told from here on waits in the connection, so nothing is lost before the client reads.
            connections.Open(connection);
            yield return new LiveEvent(LiveEventNames.Connected, new LiveConnected(keepAliveSeconds));

            long sentAt = clock.GetTimestamp();
            announcing = AnnounceAsync();
            while (await connection.NextAsync(LongestWait(connection, clock.GetElapsedTime(sentAt)), ct) is { } change)
            {
                if (await EventAsync(connection, change, ct) is { } told && !connection.IsClosed)
                {
                    yield return told;
                    sentAt = clock.GetTimestamp();
                }
            }

            if (connection.ToldReason is { } reason)
            {
                yield return new LiveEvent(LiveEventNames.Closed, new LiveClosed(reason));
            }
        }
        finally
        {
            connections.Close(connection);
            connection.Ended();

            // A client that is gone at once ends this before it was begun.
            await (announcing ?? AnnounceAsync());
            await TellPresenceAsync(presence => presence.ClosedAsync(connection.UserId, CancellationToken.None));
        }

        // Holds up no event of this connection: it is about what others are told.
        Task AnnounceAsync() => TellPresenceAsync(presence => presence.AnnounceAsync(connection.UserId, CancellationToken.None));
    }

    /// <summary>What to send for the change, if anything. When that cannot be worked out the connection closes: the client
    /// connects again and reads everything, where an event left out would never be missed.</summary>
    private async Task<LiveEvent?> EventAsync(LiveConnection connection, LiveChange change, CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<PortalReads>().Know(change.IsPortalClosed);
            return await scope.ServiceProvider.GetRequiredService<SignInWrites>().EndWithSignInAsync(connection, ct)
                ? null
                : await scope.ServiceProvider.GetRequiredService<LiveReads>().EventAsync(change, ct);
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                LogEventFailed(logger, ex);
            }

            connections.Close(connection);
            return null;
        }
    }

    /// <summary>Does not stand in the way of the connection when it fails: <see cref="LiveSweeper"/> does it later.</summary>
    private async Task TellPresenceAsync(Func<PresenceWrites, Task> tell)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            await tell(scope.ServiceProvider.GetRequiredService<PresenceWrites>());
        }
        catch (Exception ex)
        {
            LogPresenceFailed(logger, ex);
        }
    }

    /// <summary>Until the next keep-alive, counted from the last event the client was sent, or until the sign-in ends when
    /// that is sooner.</summary>
    private TimeSpan LongestWait(LiveConnection connection, TimeSpan silentFor)
    {
        TimeSpan keepAlive = TimeSpan.FromSeconds(keepAliveSeconds) - silentFor;
        TimeSpan signedIn = connection.SignInEnds - clock.GetUtcNow();
        return signedIn >= keepAlive ? keepAlive : signedIn > TimeSpan.Zero ? signedIn + TimeSpan.FromMilliseconds(1) : TimeSpan.Zero;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "What to send on a live connection could not be worked out; the connection is closed.")]
    private static partial void LogEventFailed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Coming online or going offline could not be written or told; it is tried again in a while.")]
    private static partial void LogPresenceFailed(ILogger logger, Exception ex);
}
