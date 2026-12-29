using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;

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
    private readonly List<Action<bool>> watchers = [];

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

    /// <summary>For who has to know how the commit itself went. <paramref name="tell"/> gets true once the data is there, and false when nobody can tell whether it is:
    /// the connection broke while the database committed. It hears nothing when the command certainly left nothing behind.</summary>
    internal void Watch(Action<bool> tell) => watchers.Add(tell);

    /// <summary>Commits the command. It is not cancelled with the request: whoever went away meanwhile would leave a commit that may or may not have happened.</summary>
    internal async Task CommitAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.CommitAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Only an error that the database answers with says that it rolled back. One that ends the session can come after the commit.
            if (ex is not PostgresException { InvariantSeverity: "ERROR" })
            {
                Tell(false);
            }

            throw;
        }

        Tell(true);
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

    internal void Discard()
    {
        actions.Clear();
        watchers.Clear();
    }

    private void Tell(bool isCommitted)
    {
        Action<bool>[] told = [.. watchers];
        watchers.Clear();
        Array.ForEach(told, tell => tell(isCommitted));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "An after-commit action failed; the command's changes are already saved.")]
    private static partial void LogActionFailed(ILogger logger, Exception ex);
}
