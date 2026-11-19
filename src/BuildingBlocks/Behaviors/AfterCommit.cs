namespace BuildingBlocks.Behaviors;

/// <summary>
/// Work that must happen only once the command's transaction has committed, such as handing an email to
/// the background sender: if the command fails or rolls back, nothing runs. Scoped to the request; the
/// command transaction decorator runs or discards the queue.
/// </summary>
public sealed class AfterCommit
{
    private readonly List<Action> actions = [];

    public void Add(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        actions.Add(action);
    }

    internal void Run()
    {
        Action[] pending = [.. actions];
        actions.Clear();
        foreach (Action action in pending)
        {
            action();
        }
    }

    internal void Discard() => actions.Clear();
}
