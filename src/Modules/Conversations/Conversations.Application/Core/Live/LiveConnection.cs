using System.Threading.Channels;

namespace Conversations.Application.Core.Live;

/// <summary>One open live connection of a user. Changes wait here for the connection to send them, so whoever adds one
/// never waits for the client.</summary>
internal sealed class LiveConnection(Guid userId, Guid sessionId, DateTimeOffset signInEnds, Action abort, TimeSpan? timeToEnd = null)
{
    /// <summary>How many changes may wait. A client that is further behind is cut, and reads everything again when it
    /// comes back.</summary>
    public const int QueueLimit = 100;

    private static readonly TimeSpan DefaultTimeToEnd = TimeSpan.FromSeconds(5);

    private readonly Channel<LiveChange> queue = Channel.CreateBounded<LiveChange>(new BoundedChannelOptions(QueueLimit) { SingleReader = true });
    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Closing? closing;

    public Guid UserId => userId;

    public Guid SessionId => sessionId;

    public DateTimeOffset SignInEnds => signInEnds;

    /// <summary>When it was last looked whether this user is someone whose presence others see, and written down that they
    /// were there; at first, when they connected.</summary>
    public DateTimeOffset SeenLookedAt { get; set; }

    public bool IsClosed => Volatile.Read(ref closing) is not null;

    /// <summary>Why it was closed, for the reasons the client is told.</summary>
    public string? ToldReason => Volatile.Read(ref closing)?.ToldReason;

    /// <summary>False when the queue is full.</summary>
    public bool TryAdd(LiveChange change) => IsClosed || queue.Writer.TryWrite(change);

    /// <summary>The next change, <see cref="NoChange"/> when none came for <paramref name="wait"/>, or null when the
    /// connection is over.</summary>
    public async Task<LiveChange?> NextAsync(TimeSpan wait, CancellationToken ct)
    {
        // Overdue, so it comes before whatever waits.
        if (wait <= TimeSpan.Zero)
        {
            return ct.IsCancellationRequested || IsClosed ? null : NoChange.Instance;
        }

        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
        quiet.CancelAfter(wait);
        try
        {
            return await queue.Reader.WaitToReadAsync(quiet.Token) && !IsClosed && queue.Reader.TryRead(out LiveChange? change) ? change : null;
        }
        catch (OperationCanceledException)
        {
            return ct.IsCancellationRequested || IsClosed ? null : NoChange.Instance;
        }
    }

    /// <summary>Nothing more is sent, not even what waits. The connection ends by itself, or is cut: at once when it
    /// <paramref name="isStuck"/>, and otherwise when it takes too long. With a <paramref name="toldReason"/>, saying
    /// that is the last thing it does.</summary>
    public void Close(bool isStuck = false, string? toldReason = null)
    {
        if (Interlocked.CompareExchange(ref closing, new Closing(toldReason), null) is null)
        {
            queue.Writer.TryComplete();
            _ = CutAsync(isStuck);
        }
    }

    /// <summary>The connection sends nothing more.</summary>
    public void Ended() => ended.TrySetResult();

    private async Task CutAsync(bool isStuck)
    {
        // Not on the thread of whoever closes it: cutting a connection runs what waits for it.
        await Task.Yield();
        if (!isStuck)
        {
            try
            {
                await ended.Task.WaitAsync(timeToEnd ?? DefaultTimeToEnd);
                return;
            }
            catch (TimeoutException)
            {
                // The client does not take what was already on its way.
            }
        }
        else if (ended.Task.IsCompleted)
        {
            // What there was to cut is over, and may be another request by now.
            return;
        }

        abort();
    }

    private sealed record Closing(string? ToldReason);
}
