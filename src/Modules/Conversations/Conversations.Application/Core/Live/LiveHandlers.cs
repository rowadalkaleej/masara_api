using System.Runtime.CompilerServices;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Conversations.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;

namespace Conversations.Application.Core.Live;

/// <summary>Sends a connection what it is told, for as long as it is open. Every question to the database is asked in a
/// scope of its own, closed before the event is sent: a connection that waits holds nothing.</summary>
internal sealed class OpenLiveConnectionHandler(
    ILiveConnections connections, IServiceScopeFactory scopes, ICurrentUser currentUser, IConfiguration configuration, TimeProvider clock)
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
        try
        {
            bool cameOnline = connections.Open(connection);
            await using (AsyncServiceScope scope = scopes.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<PresenceWrites>().OpenedAsync(connection, cameOnline, ct);
            }

            yield return new LiveEvent(LiveEventNames.Connected, new LiveConnected(keepAliveSeconds));

            while (await connection.NextAsync(LongestWait(connection), ct) is { } change)
            {
                LiveEvent? told;
                await using (AsyncServiceScope scope = scopes.CreateAsyncScope())
                {
                    told = await scope.ServiceProvider.GetRequiredService<LiveReads>().EventAsync(connection, change, ct);
                }

                if (told is not null && !connection.IsClosed)
                {
                    yield return told;
                }
            }
        }
        finally
        {
            connections.Close(connection);
            connection.Ended();
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PresenceWrites>().ClosedAsync(connection.UserId, CancellationToken.None);
        }
    }

    /// <summary>Until the next keep-alive, or until the sign-in ends when that is sooner.</summary>
    private TimeSpan LongestWait(LiveConnection connection)
    {
        var keepAlive = TimeSpan.FromSeconds(keepAliveSeconds);
        TimeSpan signedIn = connection.SignInEnds - clock.GetUtcNow();
        return signedIn >= keepAlive ? keepAlive : signedIn > TimeSpan.Zero ? signedIn + TimeSpan.FromMilliseconds(1) : TimeSpan.Zero;
    }
}