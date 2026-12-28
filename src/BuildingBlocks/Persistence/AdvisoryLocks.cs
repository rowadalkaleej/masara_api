using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace BuildingBlocks.Persistence;

/// <summary>
/// Makes commands about the same thing, or the same two things such as a branch and a person in it, run one after the other
/// from here to the end of the transaction. It holds nothing outside a transaction; the command decorator opens one for
/// every command. Everything that the command decides on is read after the lock.
/// <para>The purpose says what the lock protects, for example <c>education.days_off</c>: commands with the same ids and
/// another purpose do not wait for each other.</para>
/// </summary>
public static class AdvisoryLocks
{
    /// <summary>For commands about one thing, for example a branch.</summary>
    public static Task LockAsync(this DatabaseFacade database, string purpose, Guid id, CancellationToken ct) =>
        LockAsync(database, Key(purpose, id), ct);

    /// <summary>The same without waiting. False when somebody else holds it.</summary>
    public static Task<bool> TryLockAsync(this DatabaseFacade database, string purpose, Guid id, CancellationToken ct) =>
        database.SqlQuery<bool>($"select pg_try_advisory_xact_lock({Key(purpose, id)}) as \"Value\"").SingleAsync(ct);

    /// <summary>The same for many things, for a command that is about all of them. They are always taken in the order of their ids, so that two such commands
    /// never wait for each other.</summary>
    public static Task LockManyAsync(this DatabaseFacade database, string purpose, IEnumerable<Guid> ids, CancellationToken ct)
    {
        long[] keys = [.. ids.Distinct().Order().Select(id => Key(purpose, id))];
        return keys.Length == 0 ? Task.CompletedTask
            : database.ExecuteSqlAsync($"select pg_advisory_xact_lock(k.key) from unnest({keys}) with ordinality as k(key, place) order by k.place", ct);
    }

    /// <summary>For commands that only need the thing to stay as it is: they do not wait for each other. They and the commands
    /// that take <see cref="LockAsync(DatabaseFacade, string, Guid, CancellationToken)"/> for the same thing do. A command
    /// takes one of the two, never both for one thing: two that both held this one would wait for each other.</summary>
    public static Task LockSharedAsync(this DatabaseFacade database, string purpose, Guid id, CancellationToken ct) =>
        database.ExecuteSqlAsync($"select pg_advisory_xact_lock_shared({Key(purpose, id)})", ct);

    /// <summary>For commands about two things together. Every command with this purpose gives them in the same order.</summary>
    public static Task LockPairAsync(this DatabaseFacade database, string purpose, Guid first, Guid second, CancellationToken ct) =>
        LockAsync(database, Key(purpose, first, second), ct);

    /// <summary>The number that PostgreSQL locks. All locks share one set of numbers in the whole database: two that happen
    /// to get the same one only wait for each other.</summary>
    public static long Key(string purpose, params ReadOnlySpan<Guid> ids)
    {
        // The zero byte ends the purpose. Not string.GetHashCode, which differs in every process.
        List<byte> of = [.. Encoding.UTF8.GetBytes(purpose), 0];
        foreach (Guid id in ids)
        {
            of.AddRange(id.ToByteArray(bigEndian: true));
        }

        return BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData([.. of]));
    }

    private static Task<int> LockAsync(DatabaseFacade database, long key, CancellationToken ct) =>
        database.ExecuteSqlAsync($"select pg_advisory_xact_lock({key})", ct);
}
