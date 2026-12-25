using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Integration.Tests;

/// <summary>Counts and keeps the SQL commands that one module's DbContext, or every one when none is named, runs while it is
/// alive (EF Core's diagnostic events), for "a fixed number of queries whatever the data" checks. Tests in the collection run
/// one at a time.</summary>
internal sealed class QueryCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly string? contextName;
    private readonly ConcurrentQueue<string> commands = [];
    private readonly IDisposable allListeners;
    private readonly List<IDisposable> subscriptions = [];
    private int count;

    public QueryCounter(string? contextName = null)
    {
        this.contextName = contextName;
        allListeners = DiagnosticListener.AllListeners.Subscribe(this);
    }

    public int Count => Volatile.Read(ref count);

    public IReadOnlyCollection<string> Commands => commands;

    public void Reset()
    {
        Interlocked.Exchange(ref count, 0);
        commands.Clear();
    }

    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == DbLoggerCategory.Name)
        {
            lock (subscriptions)
            {
                subscriptions.Add(value.Subscribe(this));
            }
        }
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Key == RelationalEventId.CommandExecuted.Name
            && value.Value is CommandExecutedEventData data
            && (contextName is null || data.Context?.GetType().Name == contextName))
        {
            commands.Enqueue(data.Command.CommandText);
            Interlocked.Increment(ref count);
        }
    }

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose()
    {
        allListeners.Dispose();
        lock (subscriptions)
        {
            subscriptions.ForEach(s => s.Dispose());
        }
    }
}
