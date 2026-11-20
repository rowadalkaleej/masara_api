using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Behaviors;

/// <summary>
/// Work that must happen only once the command's transaction has committed, such as handing an email to
/// the background sender, deleting a replaced file or forgetting a cached session: if the command fails or
/// rolls back, nothing runs. Scoped to the request; the command transaction decorator runs or discards the
/// queue. The data is already committed when these run, so a failing action is logged, not thrown.
/// </summary>
public sealed partial class AfterCommit(ILogger<AfterCommit> logger)
{
    private readonly List<Func<Task>> actions = [];

    public void Add(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        actions.Add(() =>
        {
            action();
            return Task.CompletedTask;
        });
    }

    public void Add(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        actions.Add(action);
    }

    internal async Task RunAsync()
    {
        Func<Task>[] pending = [.. actions];
        actions.Clear();
        foreach (Func<Task> action in pending)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                LogActionFailed(logger, ex);
            }
        }
    }

    internal void Discard() => actions.Clear();

    [LoggerMessage(Level = LogLevel.Error, Message = "An after-commit action failed; the command's changes are already saved.")]
    private static partial void LogActionFailed(ILogger logger, Exception ex);
}
