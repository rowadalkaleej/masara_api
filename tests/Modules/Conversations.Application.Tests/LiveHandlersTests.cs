using BuildingBlocks;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Conversations.Application.Tests;

public sealed class LiveHandlersTests
{
    /// <summary>It takes the first event and no more, so nothing after that event runs but the end.</summary>
    [Fact]
    public async Task AClientThatIsGoneAtOnce_IsStillAnnounced_AndTheFirstEventAsksNothing()
    {
        int asked = 0;
        IServiceScopeFactory scopes = Substitute.For<IServiceScopeFactory>();
        scopes.CreateScope().Returns(_ =>
        {
            asked++;
            throw new InvalidOperationException("The database is away.");
        });
        var khaled = Guid.CreateVersion7();
        ICurrentUser currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(khaled);
        LiveConnections connections = new(Substitute.For<IHostApplicationLifetime>(), TimeProvider.System);
        OpenLiveConnectionHandler handler = new(connections, scopes, currentUser, new ConfigurationBuilder().Build(), TimeProvider.System,
            NullLogger<OpenLiveConnectionHandler>.Instance);
        IAsyncEnumerable<LiveEvent> events = (await handler.HandleAsync(new OpenLiveConnectionQuery(DateTimeOffset.MaxValue, () => { }))).Value!;

        await using (IAsyncEnumerator<LiveEvent> client = events.GetAsyncEnumerator())
        {
            Assert.True(await client.MoveNextAsync());
            Assert.Equal(LiveEventNames.Connected, client.Current.Name);
            Assert.Equal(0, asked);
            Assert.Single(connections.All);
        }

        // Once to announce, once to write when they were last seen. Both failed, so the sweep has both to do.
        Assert.Equal(2, asked);
        Assert.Empty(connections.All);
        Assert.Equal([khaled], connections.Unannounced);
    }
}
