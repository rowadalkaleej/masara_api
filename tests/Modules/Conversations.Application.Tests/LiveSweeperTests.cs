using Conversations.Application.Core.Live;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Conversations.Application.Tests;

public sealed class LiveSweeperTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>A database that takes too long ends in the same exception as a host that stops.</summary>
    [Fact]
    public async Task ACancelledQuestion_DoesNotStopTheLoop_AndTheHostDoes()
    {
        int asked = 0;
        TaskCompletionSource goesOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IServiceScopeFactory scopes = Substitute.For<IServiceScopeFactory>();
        scopes.CreateScope().Returns(_ =>
        {
            if (Interlocked.Increment(ref asked) == 20)
            {
                goesOn.SetResult();
            }

            throw new TaskCanceledException("The database took too long.");
        });
        FastClock clock = new();
        LiveConnections connections = new(Substitute.For<IHostApplicationLifetime>(), clock);
        using LiveSweeper sweeper = new(connections, new TypingState(), scopes, new ConfigurationBuilder().Build(), clock, NullLogger<LiveSweeper>.Instance);

        await sweeper.StartAsync(CancellationToken.None);
        await goesOn.Task.WaitAsync(Timeout);
        Assert.False(sweeper.ExecuteTask!.IsCompleted);

        await sweeper.StopAsync(CancellationToken.None).WaitAsync(Timeout);
        Assert.True(sweeper.ExecuteTask.IsCompletedSuccessfully);
    }

    /// <summary>Its timers do not keep anyone waiting.</summary>
    private sealed class FastClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5));
    }
}
