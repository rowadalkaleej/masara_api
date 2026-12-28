using BuildingBlocks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conversations.Application.Core.Live;

/// <summary>What has to happen around live connections although nobody does anything: those whose sign-in has ended are closed,
/// and it is written down and told who is still there and who is gone. A loop of its own, because the periodic jobs run minutes apart.</summary>
internal sealed partial class LiveSweeper(
    ILiveConnections connections, TypingState typing, IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock,
    ILogger<LiveSweeper> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!BackgroundLoops.Enabled(configuration))
        {
            return;
        }

        using PeriodicTimer timer = new(Interval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SweepAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    /// <summary>One round, which tests run themselves. What fails is logged, holds up nothing else, and is tried again in the
    /// next round.</summary>
    internal async Task SweepAsync(CancellationToken ct)
    {
        await TryAsync(async services =>
        {
            SignInWrites signIns = services.GetRequiredService<SignInWrites>();
            foreach (LiveConnection connection in connections.All)
            {
                await signIns.EndWithSignInAsync(connection, ct);
            }
        }, ct);
        await TryAsync(services => services.GetRequiredService<SignInWrites>().EndWithPortalAsync(ct), ct);
        await TryAsync(services => services.GetRequiredService<PresenceWrites>().WriteOpenAsync(ct), ct);
        foreach (Guid userId in connections.Unannounced)
        {
            await TryAsync(services => services.GetRequiredService<PresenceWrites>().AnnounceAsync(userId, ct), ct);
        }

        foreach (Guid userId in connections.Gone)
        {
            await TryAsync(services => services.GetRequiredService<PresenceWrites>().GoneAsync(userId, ct), ct);
        }

        typing.Forget(clock.GetUtcNow());
    }

    /// <summary>Only the host stopping ends the round: a question to the database that is cancelled is a failure like
    /// others.</summary>
    private async Task TryAsync(Func<IServiceProvider, Task> step, CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            await step(scope.ServiceProvider);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogStepFailed(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Looking after the live connections failed; it is tried again in a few seconds.")]
    private static partial void LogStepFailed(ILogger logger, Exception ex);
}
