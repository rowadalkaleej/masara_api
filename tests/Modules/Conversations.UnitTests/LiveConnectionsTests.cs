using Conversations.Application.Core.Live;
using Microsoft.Extensions.Hosting;

namespace Conversations.UnitTests;

/// <summary>What the acceptance tests cannot show quickly: clients that take nothing, and hosts that stop.</summary>
public sealed class LiveConnectionsTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly Lifetime lifetime = new();
    private readonly LiveConnections connections;
    private readonly Guid khaled = Guid.CreateVersion7();
    private readonly Guid hind = Guid.CreateVersion7();

    public LiveConnectionsTests() => connections = new LiveConnections(lifetime, TimeProvider.System);

    public void Dispose() => lifetime.Dispose();

    [Fact]
    public async Task AClientThatTakesNothing_IsCut_AndHoldsUpNobody()
    {
        TaskCompletionSource cut = new(TaskCreationOptions.RunContinuationsAsynchronously);
        LiveConnection stuck = Open(khaled, cut.SetResult);
        LiveConnection other = Open(khaled);
        LiveConnection hinds = Open(hind);

        for (int i = 0; i < LiveConnection.QueueLimit; i++)
        {
            connections.Send([khaled, hind], NoChange.Instance);
            Assert.NotNull(await NextAsync(other));
            Assert.NotNull(await NextAsync(hinds));
        }

        Assert.False(stuck.IsClosed);
        connections.Send([khaled, hind], NoChange.Instance);

        Assert.True(stuck.IsClosed);
        await cut.Task.WaitAsync(Timeout);
        Assert.Null(await NextAsync(stuck));
        Assert.Equal([other, hinds], connections.All);
        Assert.NotNull(await NextAsync(other));
        Assert.NotNull(await NextAsync(hinds));
    }

    [Fact]
    public async Task AClosedConnection_SendsNothingMore_AlsoNotWhatWaited()
    {
        LiveConnection connection = Open(khaled);
        connections.Send([khaled], NoChange.Instance);

        connections.Close(connection);

        Assert.Null(await NextAsync(connection));
        Assert.Empty(connections.All);
    }

    [Fact]
    public async Task AConnectionThatEndsByItself_IsNotCut_AndOneThatDoesNot_Is()
    {
        TaskCompletionSource cut = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool wasCut = false;
        LiveConnection ends = Open(khaled, () => wasCut = true);
        LiveConnection hangs = Open(khaled, cut.SetResult);

        connections.Close(ends);
        ends.Ended();
        connections.Close(hangs);

        await cut.Task.WaitAsync(Timeout);
        Assert.False(wasCut);
    }

    [Fact]
    public async Task WhenTheHostStops_EveryConnectionCloses_AndNoneOpens()
    {
        LiveConnection before = Open(khaled);

        lifetime.StopApplication();
        LiveConnection after = Open(hind);

        Assert.Null(await NextAsync(before));
        Assert.Null(await NextAsync(after));
        Assert.Empty(connections.All);
    }

    [Fact]
    public void OnlyTheFirstConnection_BringsAUserOnline()
    {
        LiveConnection first = New(khaled, () => { });
        Assert.False(connections.IsOnline(khaled));
        Assert.True(connections.Open(first));
        Assert.False(connections.Open(New(khaled, () => { })));

        connections.Close(first);

        Assert.True(connections.IsOnline(khaled));
        Assert.Null(connections.LastClosedAt(khaled));
        Assert.Empty(connections.TakeGone());
    }

    private static Task<LiveChange?> NextAsync(LiveConnection connection) =>
        connection.NextAsync(Timeout, CancellationToken.None).WaitAsync(Timeout);

    private static LiveConnection New(Guid user, Action abort) => new(user, Guid.CreateVersion7(), DateTimeOffset.MaxValue, abort, TimeSpan.FromMilliseconds(200));

    private LiveConnection Open(Guid user, Action? abort = null)
    {
        LiveConnection connection = New(user, abort ?? (() => { }));
        connections.Open(connection);
        return connection;
    }

    private sealed class Lifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource stopping = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => stopping.Token;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => stopping.Cancel();

        public void Dispose() => stopping.Dispose();
    }
}
