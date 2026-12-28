using BuildingBlocks.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BuildingBlocks.UnitTests;

public class PlatformGateTests
{
    private readonly PlatformGate gate = new();

    [Fact]
    public async Task ItStartsClosed_AndCanCloseAgain()
    {
        Assert.False(gate.IsOpen);
        Task first = gate.WaitUntilOpenAsync(CancellationToken.None);
        gate.Open();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(gate.IsOpen);

        gate.Close("one");
        Task second = gate.WaitUntilOpenAsync(CancellationToken.None);
        gate.Close("two");
        Assert.Equal((false, "two"), (second.IsCompleted, gate.ClosedBecause));

        gate.Open();
        await second.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>What closed the platform has to be tried again, or it would stay closed until somebody restarts it.</summary>
    [Fact]
    public async Task WhileItIsClosed_OnlyAJobThatSaysSoRuns()
    {
        List<string> ran = [];
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<IPeriodicJob>(new Job("closes", () => { ran.Add("closes"); gate.Close("x"); }, runsWhileClosed: true))
            .AddSingleton<IPeriodicJob>(new Job("ordinary", () => ran.Add("ordinary"), runsWhileClosed: false))
            .BuildServiceProvider();
        using PeriodicJobWorker worker = new(
            services.GetRequiredService<IServiceScopeFactory>(), gate, new ConfigurationBuilder().Build(), NullLogger<PeriodicJobWorker>.Instance);

        gate.Open();
        await worker.RunAllJobsAsync(CancellationToken.None);
        await worker.RunAllJobsAsync(CancellationToken.None);
        Assert.Equal(["closes", "closes"], ran);
    }

    private sealed class Job(string name, Action run, bool runsWhileClosed) : IPeriodicJob
    {
        public string Name => name;

        public bool RunsWhileClosed => runsWhileClosed;

        public Task RunAsync(CancellationToken ct)
        {
            run();
            return Task.CompletedTask;
        }
    }
}
