using Microsoft.EntityFrameworkCore;
using Students.Domain.Erasure;
using Students.Infrastructure.Erasure;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <param name="Erasures">Those that the database does not know, by the ledger. At least one.</param>
internal sealed record RestoredStudent(Guid StudentId, IReadOnlyList<LedgerEntry> Erasures);

/// <summary>The erasure ledger beside the database: what is written to it, and whether the database knows what it says.</summary>
internal sealed class ErasureLedgerWrites(StudentsDbContext db, ErasureLedger ledger, TimeProvider clock)
{
    /// <summary>
    /// Which transactions the numbers belong to: the server, and its timeline, which changes when the server itself is set back to an earlier moment.
    /// Restoring a dump changes neither, so afterwards the server still knows what became of a transaction that the dump does not have.
    /// </summary>
    private const string DatabaseSql =
        "(SELECT system_identifier::text FROM pg_control_system()) || ':' || left(pg_walfile_name(pg_current_wal_insert_lsn()), 8)";

    /// <summary>The database remembers that its ledger was made. As long as it does not, the ledger is made from the erasures that the database has. One that is there keeps
    /// its entries: the database can be a backup from before this was remembered.</summary>
    public async Task MakeOnceAsync(CancellationToken ct)
    {
        if (await db.ErasureLedgerMarks.AnyAsync(ct))
        {
            return;
        }

        ledger.Create();
        HashSet<LedgerEntry> there = [.. (await ledger.ReadAsync(ct)).Where(e => !e.IsPending).Select(e => BareOf(e.Entry))];
        DateTimeOffset now = clock.GetUtcNow();
        // A day more: the ledger itself takes out what is too old.
        DateTimeOffset from = now.AddDays(-KeptUntil.BackupDays - 1);
        foreach (StudentErasureRecord erasure in await db.Erasures.AsNoTracking().Where(e => e.ErasedAt >= from).ToListAsync(ct))
        {
            LedgerEntry entry = new(erasure.StudentId, erasure.Rest, erasure.Medical, DayOf(erasure.ErasedAt), null, null, null);
            if (there.Add(entry))
            {
                await ledger.AddConfirmedAsync(entry, ct);
            }
        }

        db.ErasureLedgerMarks.Add(new ErasureLedgerMark { MadeAt = now });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>In the transaction of the erasure, as the last thing before the commit. The entry erases nobody until <see cref="ErasureLedger.Confirm"/>, or
    /// <see cref="SettleAsync"/> after a crash.</summary>
    public async Task<Guid> AddAsync(StudentErasureRecord record, CancellationToken ct)
    {
        string transaction = await db.Database.SqlQuery<string>($"SELECT pg_current_xact_id()::text AS \"Value\"").SingleAsync(ct);
        DateOnly erasedOn = DayOf(record.ErasedAt);
        DateOnly today = DayOf(clock.GetUtcNow());
        return await ledger.AddPendingAsync(
            new LedgerEntry(record.StudentId, record.Rest, record.Medical, erasedOn, erasedOn == today ? null : today, await DatabaseAsync(ct), transaction), ct);
    }

    /// <summary>Confirms the pending entries whose erasure was committed, and drops those whose erasure was not. Throws when nobody can tell.</summary>
    public async Task SettleAsync(CancellationToken ct)
    {
        StoredLedgerEntry[] pending = [.. (await ledger.ReadAsync(ct)).Where(e => e.IsPending)];
        if (pending.Length == 0)
        {
            return;
        }

        string database = await DatabaseAsync(ct);
        HashSet<Guid> unknownToTheDatabase = [.. (await UnknownAsync(pending, ct)).Select(e => e.Id)];
        List<Guid> unsettled = [];
        foreach (StoredLedgerEntry entry in pending)
        {
            string? status = !unknownToTheDatabase.Contains(entry.Id) ? "committed"
                : entry.Entry.Database != database || entry.Entry.Transaction is null ? null
                : await db.Database.SqlQuery<string?>($"SELECT pg_xact_status({entry.Entry.Transaction}::text::xid8) AS \"Value\"").SingleAsync(ct);
            switch (status)
            {
                case "committed":
                    ledger.Confirm(entry.Id);
                    break;
                case "aborted":
                    ledger.Drop(entry.Id);
                    break;
                case "in progress":
                    // Settled later.
                    break;
                default:
                    unsettled.Add(entry.Id);
                    break;
            }
        }

        if (unsettled.Count > 0)
        {
            throw new ErasureLedgerException(
                $"Entries of the erasure ledger of which nobody can tell whether their erasure was committed: {unsettled.Count}.", string.Join(", ", unsettled));
        }
    }

    /// <summary>The erased students whom a restored backup brought back into the database.</summary>
    public async Task<IReadOnlyList<RestoredStudent>> FindRestoredAsync(CancellationToken ct)
    {
        ILookup<Guid, LedgerEntry> unknown = (await UnknownAsync([.. (await ledger.ReadAsync(ct)).Where(e => !e.IsPending)], ct))
            .Select(e => BareOf(e.Entry)).Distinct().ToLookup(e => e.StudentId);
        Guid[] ids = [.. unknown.Select(e => e.Key)];
        // One who is not there at all came after the backup.
        Guid[] here = ids.Length == 0 ? [] : await db.Students.Where(s => ids.Contains(s.Id)).Select(s => s.Id).ToArrayAsync(ct);
        return [.. here.Select(id => new RestoredStudent(id, [.. unknown[id].OrderBy(e => e.ErasedOn)]))];
    }

    /// <summary>The entries of which the database has not every part, erased from the same student on that day or later.</summary>
    private async Task<IReadOnlyList<StoredLedgerEntry>> UnknownAsync(IReadOnlyList<StoredLedgerEntry> entries, CancellationToken ct)
    {
        Guid[] ids = [.. entries.Select(e => e.Entry.StudentId).Distinct()];
        ILookup<Guid, StudentErasureRecord> known = (ids.Length == 0 ? [] : await db.Erasures.AsNoTracking().Where(e => ids.Contains(e.StudentId)).ToListAsync(ct))
            .ToLookup(e => e.StudentId);
        return [.. entries.Where(e =>
        {
            StudentErasureRecord[] since = [.. known[e.Entry.StudentId].Where(k => DayOf(k.ErasedAt) >= e.Entry.ErasedOn)];
            return e.Entry.Rest && !since.Any(k => k.Rest) || e.Entry.Medical && !since.Any(k => k.Medical);
        })];
    }

    private Task<string> DatabaseAsync(CancellationToken ct) => db.Database.SqlQueryRaw<string>($"SELECT {DatabaseSql} AS \"Value\"").SingleAsync(ct);

    /// <summary>What was erased, without what the ledger notes for itself.</summary>
    private static LedgerEntry BareOf(LedgerEntry entry) => entry with { ErasedAgainOn = null, Database = null, Transaction = null };

    private static DateOnly DayOf(DateTimeOffset moment) => DateOnly.FromDateTime(moment.UtcDateTime);
}
