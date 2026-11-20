namespace Integration.Tests;

/// <summary>A <see cref="TimeProvider"/> tests can move forward. Starts at, and resets to, the real time.</summary>
public sealed class MutableClock : TimeProvider
{
    private TimeSpan offset;

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + offset;

    public void Advance(TimeSpan by) => offset += by;

    public void Reset() => offset = TimeSpan.Zero;
}
