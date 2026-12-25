using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace BuildingBlocks.Persistence;

/// <summary>
/// Makes commands about the same thing, or the same two things such as a branch and a person in it, run one after the other
/// from here to the end of the transaction. It holds nothing outside a transaction; the command decorator opens one for
/// every command.
/// </summary>
public static class AdvisoryLocks
{
    /// <summary>Lock keys are shared by the whole database: two pairs that happen to get one key only wait for each
    /// other.</summary>
    public static Task LockPairAsync(this DatabaseFacade database, Guid first, Guid second, CancellationToken ct)
    {
        long key = BitConverter.ToInt64(first.ToByteArray(), 0) ^ BitConverter.ToInt64(second.ToByteArray(), 8);
        return database.ExecuteSqlAsync($"select pg_advisory_xact_lock({key})", ct);
    }

    /// <summary>The same for commands about one thing, for example a branch.</summary>
    public static Task LockAsync(this DatabaseFacade database, Guid id, CancellationToken ct) => database.LockPairAsync(id, id, ct);
}
