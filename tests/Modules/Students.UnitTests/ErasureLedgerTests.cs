using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Students.Infrastructure.Erasure;

namespace Students.UnitTests;

/// <summary>What the erasure ledger keeps on the disk, and for how long. What happens to the students in it is in the integration tests.</summary>
public sealed class ErasureLedgerTests : IDisposable
{
    private static readonly LedgerEntry Entry = new(Guid.NewGuid(), Rest: true, Medical: false, Day("2026-12-28"), null, "database", "740");

    private readonly string root = Path.Combine(Path.GetTempPath(), $"masara-ledger-{Guid.NewGuid():N}");
    private readonly TimeProvider clock = Substitute.For<TimeProvider>();
    private readonly ErasureLedger ledger;

    private string Folder => Path.Combine(root, ErasureLedger.Folder);

    public ErasureLedgerTests()
    {
        On("2026-12-28");
        ledger = new ErasureLedger(root, clock);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AnEntry_IsPendingUntilItIsConfirmed()
    {
        ledger.Create();
        Guid kept = await ledger.AddPendingAsync(Entry, CancellationToken.None);
        Guid dropped = await ledger.AddPendingAsync(Entry, CancellationToken.None);
        Assert.All(await ledger.ReadAsync(CancellationToken.None), e => Assert.True(e.IsPending));

        ledger.Confirm(kept);
        ledger.Confirm(kept);
        ledger.Drop(dropped);

        Assert.Equal(new StoredLedgerEntry(kept, IsPending: false, Entry), Assert.Single(await ledger.ReadAsync(CancellationToken.None)));
    }

    /// <summary>Whoever adds something here says of the student what no backup may bring back.</summary>
    [Fact]
    public async Task AnEntry_SaysOfTheStudentOnlyTheBareId_ThePartsAndTheDay()
    {
        ledger.Create();
        Guid id = await ledger.AddPendingAsync(Entry, CancellationToken.None);

        using var written = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Folder, $"{id}.pending")));
        Assert.Equal(["database", "erasedAgainOn", "erasedOn", "medical", "rest", "studentId", "transaction"],
            written.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AnEntry_LeavesOnceItIsOlderThanTheBackupDays()
    {
        ledger.Create();
        ledger.Confirm(await ledger.AddPendingAsync(Entry, CancellationToken.None));
        await ledger.AddPendingAsync(Entry, CancellationToken.None);

        On("2027-03-28");
        await ledger.RemoveExpiredAsync(CancellationToken.None);
        Assert.Equal(2, (await ledger.ReadAsync(CancellationToken.None)).Count);

        On("2027-03-29");
        await ledger.RemoveExpiredAsync(CancellationToken.None);
        Assert.Empty(await ledger.ReadAsync(CancellationToken.None));
        Assert.True(ledger.Exists);
    }

    /// <summary>A backup that was made between the restore and the second erasure holds the student too.</summary>
    [Fact]
    public async Task AnEntryOfAStudentErasedAgain_StaysAsLongAsABackupFromBeforeThatDay()
    {
        ledger.Create();
        await ledger.AddConfirmedAsync(Entry with { ErasedAgainOn = Day("2027-01-31") }, CancellationToken.None);

        On("2027-05-01");
        await ledger.RemoveExpiredAsync(CancellationToken.None);
        Assert.Single(await ledger.ReadAsync(CancellationToken.None));

        On("2027-05-02");
        await ledger.RemoveExpiredAsync(CancellationToken.None);
        Assert.Empty(await ledger.ReadAsync(CancellationToken.None));
    }

    /// <summary>What a power loss takes cannot be tested. That the call reaches the disk, and says so when it does not, can.</summary>
    [Fact]
    public void AFolderIsFlushed_AndOneThatIsNotThereIsAnError()
    {
        ledger.Create();
        Disk.FlushDirectory(Folder);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Throws<IOException>(() => Disk.FlushDirectory(Path.Combine(root, "nowhere")));
        }
    }

    [Fact]
    public async Task MakingTheLedgerTwice_LeavesWhatIsInIt()
    {
        ledger.Create();
        await ledger.AddConfirmedAsync(Entry, CancellationToken.None);
        ledger.Create();
        Assert.Single(await ledger.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ALedgerThatIsNotThere_OrCannotBeRead_IsNotAnEmptyOne()
    {
        // An empty folder is what a disk that was not attached looks like.
        Directory.CreateDirectory(root);
        Assert.False(ledger.Exists);
        await Assert.ThrowsAsync<ErasureLedgerException>(() => ledger.ReadAsync(CancellationToken.None));
        await Assert.ThrowsAsync<ErasureLedgerException>(() => ledger.AddPendingAsync(Entry, CancellationToken.None));

        ledger.Create();
        Assert.Empty(await ledger.ReadAsync(CancellationToken.None));
        foreach (string broken in new[] { "{", "null", "{}" })
        {
            await File.WriteAllTextAsync(Path.Combine(Folder, $"{Guid.NewGuid()}.json"), broken);
            ErasureLedgerException unreadable = await Assert.ThrowsAsync<ErasureLedgerException>(() => ledger.ReadAsync(CancellationToken.None));
            // Anybody can read the message. Which file it is, is for the log.
            Assert.DoesNotContain(".json", unreadable.Message, StringComparison.Ordinal);
            Assert.EndsWith(".json", unreadable.Ids, StringComparison.Ordinal);
            Array.ForEach(Directory.GetFiles(Folder, "*.json"), File.Delete);
        }

        await File.WriteAllTextAsync(Path.Combine(Folder, "somebody.json"), "{}");
        await Assert.ThrowsAsync<ErasureLedgerException>(() => ledger.ReadAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("/data/files", "/data/files/ledger", false)]
    [InlineData("/data/files", "/data/files", false)]
    [InlineData("/data/files", "/data/files-ledger", true)]
    [InlineData("/data/files", "/data", true)]
    [InlineData(null, null, true)]
    public void TheLedger_IsNotAmongTheUploadedFiles(string? files, string? own, bool allowed)
    {
        IConfiguration cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Files:Local:Root"] = files, [ErasureLedger.RootKey] = own }).Build();
        if (allowed)
        {
            Assert.True(Path.IsPathFullyQualified(ErasureLedger.RootOf(cfg, "/srv/masara")));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => ErasureLedger.RootOf(cfg, "/srv/masara"));
        }
    }

    [Theory]
    [InlineData(null, "/srv/masara/App_Data")]
    [InlineData("ledger", "/srv/masara/ledger")]
    [InlineData("/mnt/ledger", "/mnt/ledger")]
    public void TheRoot_StartsAtTheContentRoot_WhereverTheApiWasStarted(string? configured, string expected)
    {
        IConfiguration cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [ErasureLedger.RootKey] = configured }).Build();
        Assert.Equal(Path.GetFullPath(expected), ErasureLedger.RootOf(cfg, Path.GetFullPath("/srv/masara")));
    }

    /// <summary>What another module can name as a reason. The one that goes past a hold is not among them.</summary>
    [Fact]
    public void NobodyOutside_CanAskForTheErasureAfterARestore() =>
        Assert.Equal(["PeriodEnded", "Request"], Enum.GetNames<Contracts.Erasure.ErasureReason>());

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void On(string day) => clock.GetUtcNow().Returns(new DateTimeOffset(Day(day), new TimeOnly(12, 0), TimeSpan.Zero));
}
