using Conversations.Application.Core.Live;
using Microsoft.Extensions.Hosting;

namespace Conversations.Application.Tests;

/// <summary>What the acceptance tests cannot show quickly: clients that take nothing, and hosts that stop.</summary>
public sealed class LiveConnectionsTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly Lifetime lifetime = new();
    private readonly MovedClock clock = new();
    private readonly LiveConnections connections;
    private readonly Guid khaled = Guid.CreateVersion7();
    private readonly Guid hind = Guid.CreateVersion7();

    public LiveConnectionsTests() => connections = new LiveConnections(lifetime, clock);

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
    public async Task AStuckConnectionWhoseRequestIsOver_IsNotCut()
    {
        // Its request may by then be serving somebody else.
        TaskCompletionSource cut = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool wasCut = false;
        LiveConnection over = Open(khaled, () => wasCut = true);
        LiveConnection hangs = Open(khaled, cut.SetResult);

        over.Ended();
        over.Close(isStuck: true);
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
        connections.Open(first);
        Assert.Equal([khaled], connections.Unannounced);
        connections.Announced(khaled);
        Open(khaled);
        Assert.Empty(connections.Unannounced);

        connections.Close(first);

        Assert.True(connections.IsOnline(khaled));
        Assert.Null(connections.LastClosedAt(khaled));
        Assert.Empty(connections.Gone);
    }

    [Fact]
    public void AUserWhoIsGone_IsGivenUntilForgotten_AndHasToBeAnnouncedAgain()
    {
        LiveConnection first = Open(khaled);
        connections.Announced(khaled);
        connections.Close(first);
        DateTimeOffset? closedAt = connections.LastClosedAt(khaled);
        Assert.Null(connections.Leave(khaled));
        clock.Offset = TimeSpan.FromSeconds(31);

        Assert.Equal([khaled], connections.Gone);
        Assert.Equal(closedAt, connections.Leave(khaled));
        Assert.Equal([khaled], connections.Gone);

        // Back while the others are being told of the absence.
        Open(khaled);
        connections.Forget(khaled);

        Assert.True(connections.IsOnline(khaled));
        Assert.Equal([khaled], connections.Unannounced);
        Assert.Empty(connections.Gone);
    }

    [Fact]
    public void AUserWhoComesBackAfterTheirTime_HasToBeAnnouncedAgain_AlsoWhenNobodyHandledTheAbsence()
    {
        LiveConnection first = Open(khaled);
        connections.Announced(khaled);
        connections.Close(first);

        // Back in time: never away.
        clock.Offset = TimeSpan.FromSeconds(20);
        LiveConnection second = Open(khaled);
        Assert.Empty(connections.Unannounced);

        connections.Close(second);
        clock.Offset = TimeSpan.FromSeconds(51);
        Open(khaled);

        Assert.Equal([khaled], connections.Unannounced);
        Assert.Empty(connections.Gone);
    }

    [Fact]
    public void AUserWhoIsForgotten_IsNotGivenAgain()
    {
        connections.Close(Open(khaled));
        clock.Offset = TimeSpan.FromSeconds(31);

        connections.Forget(khaled);

        Assert.Empty(connections.Gone);
        Assert.Null(connections.LastClosedAt(khaled));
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

    private sealed class MovedClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }

        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Offset;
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
