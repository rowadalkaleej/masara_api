using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlocks.Files;
using Microsoft.Extensions.Configuration;
using Students.Domain.Erasure;

namespace Students.Infrastructure.Erasure;

/// <summary>That a student was erased, for a backup that is restored.</summary>
/// <param name="ErasedOn">In UTC. The day of the first erasure, also when a backup made it necessary to erase again.</param>
/// <param name="ErasedAgainOn">When the student was erased again after a restore. A backup that was made before that day can hold them.</param>
/// <param name="Database">With <paramref name="Transaction"/>: which transaction erased the student, to ask later whether it was committed. Null in an entry that was
/// copied from the database.</param>
internal sealed record LedgerEntry(Guid StudentId, bool Rest, bool Medical, DateOnly ErasedOn, DateOnly? ErasedAgainOn, string? Database, string? Transaction);

/// <param name="IsPending">Nobody has said yet that the erasure was committed. Such an entry erases nobody.</param>
internal sealed record StoredLedgerEntry(Guid Id, bool IsPending, LedgerEntry Entry);

/// <summary>The ledger is not as it should be. Anybody can read the message, so it has counts only.</summary>
/// <param name="ids">For the log: what the message counts.</param>
internal sealed class ErasureLedgerException(string message, string? ids = null, Exception? inner = null) : Exception(message, inner)
{
    public string? Ids { get; } = ids;
}

/// <summary>
/// The students erased in the last <see cref="KeptUntil.BackupDays"/> days, by their bare ids and outside the database: a backup that is restored does not know
/// of them. The ledger is never part of a backup, and a restore does not touch it (<c>scripts/backup</c>).
/// <para>Each entry is a file, <c>.pending</c> until its erasure is committed and <c>.json</c> from then on. They lie in a folder of their own, <see cref="Folder"/>,
/// which only <see cref="Create"/> makes. So a disk that is not attached, whose place is an empty folder, is no empty ledger.</para>
/// </summary>
internal sealed class ErasureLedger(string root, TimeProvider clock)
{
    public const string RootKey = "ErasureLedger:Root";

    /// <summary><c>scripts/backup/backup.sh</c> knows the ledger by this name.</summary>
    public const string Folder = "erasure-ledger";

    private const string Pending = ".pending";
    private const string Confirmed = ".json";
    private const string Unfinished = ".tmp";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly string folder = Path.Combine(root, Folder);

    public bool Exists => Directory.Exists(folder);

    /// <summary>Where the folder of the ledger lies: <see cref="RootKey"/>, or else <c>App_Data</c>. One that is not absolute starts at the content root. Among the uploaded
    /// files the ledger would go into their backup.</summary>
    public static string RootOf(IConfiguration cfg, string contentRoot)
    {
        string root = Path.GetFullPath(cfg[RootKey] is { Length: > 0 } configured ? configured : "App_Data", contentRoot);
        string fromFiles = Path.GetRelativePath(FileStorageRegistration.RootOf(cfg), Path.Combine(root, Folder));
        return fromFiles == "." || !fromFiles.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(fromFiles)
            ? throw new InvalidOperationException($"{RootKey} is inside Files:Local:Root. The erasure ledger must not be in a backup, so give it a folder of its own.")
            : root;
    }

    /// <summary>Changes nothing in a ledger that is there.</summary>
    public void Create()
    {
        List<string> holders = [];
        for (string missing = folder; !Directory.Exists(missing); missing = holders[^1])
        {
            holders.Add(Path.GetDirectoryName(missing)!);
        }

        Directory.CreateDirectory(folder);
        holders.ForEach(Disk.FlushDirectory);
    }

    /// <summary>On the disk when this returns, and under its name only when it is whole.</summary>
    public Task<Guid> AddPendingAsync(LedgerEntry entry, CancellationToken ct) => AddAsync(entry, Pending, ct);

    /// <summary>For an erasure that the database already has.</summary>
    public Task<Guid> AddConfirmedAsync(LedgerEntry entry, CancellationToken ct) => AddAsync(entry, Confirmed, ct);

    /// <summary>Its erasure was committed.</summary>
    public void Confirm(Guid id)
    {
        if (File.Exists(PathOf(id, Pending)))
        {
            File.Move(PathOf(id, Pending), PathOf(id, Confirmed), overwrite: true);
            Disk.FlushDirectory(folder);
        }
    }

    /// <summary>Its erasure was not committed.</summary>
    public void Drop(Guid id)
    {
        File.Delete(PathOf(id, Pending));
        Disk.FlushDirectory(folder);
    }

    public async Task<IReadOnlyList<StoredLedgerEntry>> ReadAsync(CancellationToken ct)
    {
        EnsureExists();
        List<StoredLedgerEntry> entries = [];
        foreach (string path in Files().Where(p => Path.GetExtension(p) is Pending or Confirmed))
        {
            try
            {
                entries.Add(new StoredLedgerEntry(
                    Guid.Parse(Path.GetFileNameWithoutExtension(path)), Path.GetExtension(path) == Pending,
                    JsonSerializer.Deserialize<LedgerEntry>(await File.ReadAllBytesAsync(path, ct), Json) ?? throw new JsonException("The entry is null.")));
            }
            catch (FileNotFoundException) when (Exists)
            {
                // Confirmed at this moment by the erasure that wrote it. The next comparison reads it.
            }
            catch (Exception ex) when (ex is JsonException or FormatException or IOException or UnauthorizedAccessException)
            {
                throw new ErasureLedgerException("An entry of the erasure ledger cannot be read.", Path.GetFileName(path), ex);
            }
        }

        return entries;
    }

    /// <summary>Once an entry is older than the backup days, no backup that holds the student exists. One that a power loss brings back goes the next time.</summary>
    public async Task RemoveExpiredAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        foreach (StoredLedgerEntry stored in (await ReadAsync(ct)).Where(e => (e.Entry.ErasedAgainOn ?? e.Entry.ErasedOn).AddDays(KeptUntil.BackupDays) < today))
        {
            File.Delete(PathOf(stored.Id, stored.IsPending ? Pending : Confirmed));
        }

        // Left by a process that ended while it wrote, and so before the erasure was committed.
        foreach (string path in Files().Where(p => Path.GetExtension(p) == Unfinished && File.GetLastWriteTimeUtc(p) < now.UtcDateTime.AddDays(-1)))
        {
            File.Delete(path);
        }
    }

    private async Task<Guid> AddAsync(LedgerEntry entry, string extension, CancellationToken ct)
    {
        EnsureExists();
        var id = Guid.CreateVersion7();
        string unfinished = PathOf(id, Unfinished);
        await using (FileStream file = new(unfinished, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(file, entry, Json, ct);
            file.Flush(flushToDisk: true);
        }

        File.Move(unfinished, PathOf(id, extension));
        Disk.FlushDirectory(folder);
        return id;
    }

    private string[] Files()
    {
        try
        {
            return Directory.GetFiles(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ErasureLedgerException("The erasure ledger cannot be read.", inner: ex);
        }
    }

    private void EnsureExists()
    {
        if (!Exists)
        {
            throw new ErasureLedgerException("The erasure ledger is not there.");
        }
    }

    private string PathOf(Guid id, string extension) => Path.Combine(folder, id + extension);
}

/// <summary>.NET flushes a file, but not the folder that has its name: after a power loss a new or renamed file could be gone.</summary>
internal static class Disk
{
    private const int NotSupportedHere = 22;

    /// <summary>Windows writes the names itself, and has no such call. A file system that has none either says so, and nothing more can be done there.</summary>
    public static void FlushDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        int directory = Open(Encoding.UTF8.GetBytes(path + '\0'), 0);
        if (directory < 0)
        {
            throw new IOException($"A folder could not be opened to flush it (error {Marshal.GetLastPInvokeError()}).");
        }

        try
        {
            if (Flush(directory) != 0 && Marshal.GetLastPInvokeError() is not NotSupportedHere and int error)
            {
                throw new IOException($"A folder could not be flushed (error {error}).");
            }
        }
        finally
        {
            _ = Close(directory);
        }
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open(byte[] path, int flags);

    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
    private static extern int Flush(int descriptor);

    [DllImport("libc", EntryPoint = "close")]
    private static extern int Close(int descriptor);
}
