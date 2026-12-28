namespace BuildingBlocks.Jobs;

/// <summary>
/// A scheduled job run by <see cref="PeriodicJobWorker"/> on every tick.
///
/// <para><b>Implementations must be idempotent.</b> The worker gives no at-most-once guarantee: a
/// restart mid-sweep, an overlapping tick, or a manual flush all re-run a job.</para>
///
/// <para><b>A job reads only its own module's tables.</b> Each module registers its own jobs in its
/// <c>IModule.Register</c>; the scheduling seam lives in BuildingBlocks so no module depends on another
/// for scheduling, and the process keeps one background timer for all of them.</para>
/// </summary>
public interface IPeriodicJob
{
    /// <summary>Stable identity for logging, and the key <see cref="PeriodicJobWorker"/> uses to
    /// re-resolve this job in its own scope. Must be unique across every registered job.</summary>
    string Name { get; }

    /// <summary>Also while the <see cref="PlatformGate"/> is closed: for the job that can open it.</summary>
    bool RunsWhileClosed => false;

    Task RunAsync(CancellationToken ct);
}
