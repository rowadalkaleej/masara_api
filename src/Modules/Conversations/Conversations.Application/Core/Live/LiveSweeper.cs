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

        using PeriodicTimer timer = new(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await SweepAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogSweepFailed(logger, ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    /// <summary>One round, which tests run themselves.</summary>
    internal async Task SweepAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        LiveReads reads = scope.ServiceProvider.GetRequiredService<LiveReads>();
        foreach (LiveConnection connection in connections.All)
        {
            await reads.EndWithSignInAsync(connection, ct);
        }

        PresenceWrites presence = scope.ServiceProvider.GetRequiredService<PresenceWrites>();
        await presence.WriteOpenAsync(ct);
        await presence.TellGoneAsync(ct);
        typing.Forget(clock.GetUtcNow());
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Looking after the live connections failed; it is tried again in a few seconds.")]
    private static partial void LogSweepFailed(ILogger logger, Exception ex);
}