namespace BuildingBlocks;

/// <summary>
/// Whether the platform is in use. It starts closed. Whoever closes it says why, and opens it again. While it is closed, only the health check answers, and the
/// outbox and the periodic jobs wait, but for a job that <see cref="Jobs.IPeriodicJob.RunsWhileClosed"/>.
/// </summary>
public sealed class PlatformGate
{
    private readonly Lock changing = new();
    private TaskCompletionSource opened = NotOpened();
    private string? closedBecause = "It has just started.";

    public bool IsOpen => ClosedBecause is null;

    /// <summary>Null while it is open.</summary>
    public string? ClosedBecause
    {
        get
        {
            lock (changing)
            {
                return closedBecause;
            }
        }
    }

    /// <param name="because">Anybody can read it without signing in: counts, and never an id or a name.</param>
    public void Close(string because)
    {
        lock (changing)
        {
            if (closedBecause is null)
            {
                opened = NotOpened();
            }

            closedBecause = because;
        }
    }

    public void Open()
    {
        lock (changing)
        {
            closedBecause = null;
            opened.TrySetResult();
        }
    }

    public Task WaitUntilOpenAsync(CancellationToken ct)
    {
        lock (changing)
        {
            return opened.Task.WaitAsync(ct);
        }
    }

    private static TaskCompletionSource NotOpened() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
