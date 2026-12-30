using System.Globalization;
using System.Net;
using System.Text.Json;
using BuildingBlocks.Erasure;
using BuildingBlocks.Files;
using BuildingBlocks.Jobs;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>A backup that is restored brings erased students back. They are erased again before the platform is used, by the erasure ledger.</summary>
public sealed class RestoredBackupTests(ApiFactory factory) : ErasureRequestTestBase(factory)
{
    private const string Me = "/api/v1/identity/me";

    [Fact]
    public async Task AStudentErasedSinceTheBackup_IsErasedAgain_AndThePlatformIsClosedMeanwhile()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1800000001");
        using (MultipartFormDataContent form = new() { { new ByteArrayContent(TestApi.Png), "file", "photo.png" } })
        {
            Assert.Equal(HttpStatusCode.OK, (await ahmed.PutAsync(TestApi.Url($"{Students}/{student}/photo"), form)).StatusCode);
        }

        string photo = await Factory.ScalarAsync<string>("select \"PhotoKey\" from students.students where \"Id\" = @id", ("id", student));
        await SetStatusAsync(ahmed, student, "Withdrawn");
        Guid request = await RecordAsync(ahmed, student);
        await using DatabaseCopy backup = await DatabaseCopy.TakeAsync(Factory);
        await OkAsync(ApproveAsync(ahmed, request));

        await backup.RestoreAsync();
        await AssertUntouchedAsync(student);
        // The uploaded files are restored too.
        string path = Path.Combine(Factory.FilesFolder, photo);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, TestApi.Png);

        await using (NpgsqlConnection connection = new(Factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using NpgsqlTransaction rival = await connection.BeginTransactionAsync();
            await HoldAsync(connection, rival, student);
            await using WebApplicationFactory<Program> host = AnotherStart();
            using HttpClient client = host.CreateClient();
            await UntilWaitingAsync(1);
            await AssertClosedAsync(client, "erased again first: 1", student);
            await rival.RollbackAsync();
            await UntilOpenAsync(client);
        }

        Assert.Equal(0, await CountAsync("students.student_guardians where \"StudentId\" = @id", ("id", student)));
        Assert.Equal(1, await CountAsync("""
            students.erasures where "StudentId" = @id and "Rest" and not "Medical" and "Reason" = 'BackupRestored' and "ErasedBy" is null
            """, ("id", student)));
        Assert.Null(await Factory.Services.GetRequiredService<IFileStorage>().OpenReadAsync(photo));

        // The next start finds nothing to do, and is open from the first request.
        await using WebApplicationFactory<Program> next = AnotherStart();
        using HttpClient after = next.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await after.GetAsync(TestApi.Url(Me))).StatusCode);
        Assert.Equal(1, await CountAsync("students.erasures where \"StudentId\" = @id", ("id", student)));
    }

    /// <summary>Nobody has to stop the API for this to be noticed: a timer runs the job.</summary>
    [Fact]
    public async Task ARestoreUnderARunningApi_ClosesIt_UntilTheStudentIsErasedAgain()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1800000009");
        await using DatabaseCopy backup = await DatabaseCopy.TakeAsync(Factory);
        await EraseAsync(student, ErasureParts.All);
        await using WebApplicationFactory<Program> host = AnotherStart();
        using HttpClient client = host.CreateClient();
        await AssertOpenAsync(client);

        await backup.RestoreAsync();
        await using (NpgsqlConnection connection = new(Factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using NpgsqlTransaction rival = await connection.BeginTransactionAsync();
            await HoldAsync(connection, rival, student);
            Task job = RunLedgerJobAsync(host);
            await UntilWaitingAsync(1);
            await AssertClosedAsync(client, "erased again first: 1", student);
            await rival.RollbackAsync();
            await job;
        }

        await AssertOpenAsync(client);
        Assert.Equal(0, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
    }

    /// <summary>They left, and the hold was lifted, after the backup and before the erasure. Every day counts from the first erasure, which is 10 days ago here.</summary>
    [Fact]
    public async Task WhoWasAtTheSchoolAndOnHoldInTheBackup_IsErasedAgainAllTheSame_ByTheDayOfTheFirstErasure()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid rest = await RegisterAsync(ahmed, "1800000002");
        Guid whole = await RegisterAsync(ahmed, "1800000003");
        foreach (Guid student in new[] { rest, whole })
        {
            await SetStatusAsync(ahmed, student, "Active");
            await OkAsync(PlaceHoldAsync(ahmed, student), HttpStatusCode.Created);
        }

        // A suspended one is at the school like an active one.
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{rest}/suspension", new { reason = "بانتظار المراجعة" }, HttpStatusCode.OK);
        await using DatabaseCopy backup = await DatabaseCopy.TakeAsync(Factory);
        foreach (Guid student in new[] { rest, whole })
        {
            await OkAsync(LiftHoldAsync(ahmed, student), HttpStatusCode.NoContent);
            await SetStatusAsync(ahmed, student, "Withdrawn");
            await EraseAsync(student, ErasureParts.Rest);
        }

        // One after the other: both parts are back at once.
        await EraseAsync(whole, ErasureParts.Medical);
        await backup.RestoreAsync();
        var today = DateOnly.FromDateTime(Factory.Clock.GetUtcNow().UtcDateTime);
        DateOnly first = today.AddDays(-10);
        foreach (string file in Directory.GetFiles(Factory.LedgerFolder))
        {
            await File.WriteAllTextAsync(file, (await File.ReadAllTextAsync(file)).Replace(Text(today), Text(first), StringComparison.Ordinal));
        }

        await using WebApplicationFactory<Program> host = AnotherStart();
        using HttpClient client = host.CreateClient();
        await UntilOpenAsync(client);

        Assert.Equal(0, await CountAsync("students.student_guardians where \"StudentId\" = any(@ids)", ("ids", new[] { rest, whole })));
        Assert.Equal(0, await CountAsync("students.students where \"Id\" = @id", ("id", whole)));
        // Without a day of leaving the medical records would stay for ever.
        Assert.Equal(1, await CountAsync("""
            students.students where "Id" = @id and ("LeftAt" at time zone 'UTC')::date = @first and ("LastLeftAt" at time zone 'UTC')::date = @first
            """, ("id", rest), ("first", first)));
        Assert.Equal(3, await CountAsync("""
            students.erasures where "StudentId" = any(@ids) and ("ErasedAt" at time zone 'UTC')::date = @first
            """, ("ids", new[] { rest, whole }), ("first", first)));
        Assert.Equal(2, await CountAsync("""identity.erased_accounts where ("ErasedAt" at time zone 'UTC')::date = @first""", ("first", first)));

        // A backup can have been made since the restore, so the ledger keeps them for the backup days from today.
        JsonElement[] entries = await Task.WhenAll(Directory.GetFiles(Factory.LedgerFolder).Select(async f => JsonElement.Parse(await File.ReadAllTextAsync(f))));
        Assert.Equal(3, entries.Count(e => e.GetProperty("erasedAgainOn").GetString() == Text(today) && e.GetProperty("erasedOn").GetString() == Text(first)));
        await RunLedgerJobAsync(host);
        Assert.Equal(3, await CountAsync("students.erasures where \"StudentId\" = any(@ids)", ("ids", new[] { rest, whole })));
    }

    [Fact]
    public async Task WhoCannotBeErasedAgain_KeepsThePlatformClosed_AndIsTriedAgainWithoutARestart()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1800000004");
        await using DatabaseCopy backup = await DatabaseCopy.TakeAsync(Factory);
        await EraseAsync(student, ErasureParts.All);
        await backup.RestoreAsync();

        const string failed = "could not be erased again yet: 1";
        Cause cause = new() { IsThere = true };
        await using WebApplicationFactory<Program> host = AnotherStart(b => b.ConfigureTestServices(s => s.AddSingleton(cause).AddScoped<IStudentEraser, SometimesBroken>()));
        using HttpClient client = host.CreateClient();
        for (int i = 0; !(await HealthAsync(client)).Text.Contains(failed, StringComparison.Ordinal); i++)
        {
            Assert.True(i < 200, "The health does not say that somebody could not be erased again.");
            await Task.Delay(50);
        }

        await AssertClosedAsync(client, failed, student);

        cause.IsThere = false;
        await RunLedgerJobAsync(host);
        await AssertOpenAsync(client);
        Assert.Equal(0, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
    }

    [Fact]
    public async Task OfTwoHostsThatStartAfterARestore_OneErasesAgain_AndTheOtherFindsNothingToDo()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1800000010");
        await using DatabaseCopy backup = await DatabaseCopy.TakeAsync(Factory);
        await EraseAsync(student, ErasureParts.Rest);
        await backup.RestoreAsync();

        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlTransaction rival = await connection.BeginTransactionAsync();
        await HoldAsync(connection, rival, student);
        await using WebApplicationFactory<Program> first = AnotherStart();
        await using WebApplicationFactory<Program> second = AnotherStart();
        using HttpClient one = first.CreateClient();
        await UntilWaitingAsync(1);
        using HttpClient other = second.CreateClient();
        await UntilWaitingAsync(2);
        await AssertClosedAsync(other, "The platform is closed", student);

        await rival.RollbackAsync();
        await UntilOpenAsync(one);
        await UntilOpenAsync(other);
        Assert.Equal(1, await CountAsync("students.erasures where \"StudentId\" = @id", ("id", student)));
    }

    // ---- a crash between the entry and the commit, or between the commit and its confirmation

    /// <summary>The server still knows what became of the transaction, also when the database was set back since.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEntryThatWasNotConfirmed_CountsOnlyWhenItsErasureWasCommitted(bool committed)
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1800000005");
        string entry = await PendingAsync(student, await TransactionAsync(committed));

        await using WebApplicationFactory<Program> host = AnotherStart();
        using HttpClient client = host.CreateClient();
        await UntilOpenAsync(client);

        Assert.False(File.Exists(entry));
        Assert.Equal(committed ? 0 : 1, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
    }

    [Fact]
    public async Task AnEntryOfAnotherServer_ThatNobodyCanSettle_ErasesNobody_AndKeepsThePlatformClosed()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1800000006");
        string entry = await PendingAsync(student, ("another:00000001", "740"));

        await using WebApplicationFactory<Program> host = AnotherStart();
        using HttpClient client = host.CreateClient();

        await AssertClosedAsync(client, "nobody can tell whether their erasure was committed: 1", Guid.Parse(Path.GetFileNameWithoutExtension(entry)));
        Assert.True(File.Exists(entry));
        await AssertUntouchedAsync(student);
    }

    [Fact]
    public async Task AnErasure_LeavesOneConfirmedEntry()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1800000007");
        await EraseAsync(student, ErasureParts.All);

        string file = Assert.Single(Directory.GetFiles(Factory.LedgerFolder, "*-*-*"));
        Assert.Equal(".json", Path.GetExtension(file));
        var entry = JsonElement.Parse(await File.ReadAllTextAsync(file));
        Assert.Equal((student, true, true), (entry.GetProperty("studentId").GetGuid(), entry.GetProperty("rest").GetBoolean(), entry.GetProperty("medical").GetBoolean()));
    }

    // ---- the ledger itself

    /// <summary>As after the upgrade that brings the ledger: nobody has to make it by hand.</summary>
    [Fact]
    public async Task ADatabaseWithoutALedger_GetsOne_WithTheErasuresOfTheLast90Days()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid lately = await RegisterAsync(ahmed, "1800000008");
        Guid longAgo = await RegisterAsync(ahmed, "1800000011");
        await EraseAsync(lately, ErasureParts.All);
        await EraseAsync(longAgo, ErasureParts.All);
        await Factory.ExecuteAsync("update students.erasures set \"ErasedAt\" = \"ErasedAt\" - interval '100 days' where \"StudentId\" = @id", ("id", longAgo));
        await Factory.ExecuteAsync("delete from students.erasure_ledger_marks");
        Directory.Delete(Factory.LedgerFolder, recursive: true);

        for (int start = 1; start <= 2; start++)
        {
            await using WebApplicationFactory<Program> host = AnotherStart();
            using HttpClient client = host.CreateClient();
            await AssertOpenAsync(client);
            string file = Assert.Single(Directory.GetFiles(Factory.LedgerFolder, "*.json"));
            Assert.Equal(lately, JsonElement.Parse(await File.ReadAllTextAsync(file)).GetProperty("studentId").GetGuid());
            Assert.Equal(1, await CountAsync("students.erasure_ledger_marks"));
        }
    }

    /// <summary>The folder can be there and empty: that is what a disk that is not attached looks like.</summary>
    [Fact]
    public async Task ADatabaseThatHadALedger_AndFindsNone_StaysClosed()
    {
        await using (WebApplicationFactory<Program> before = AnotherStart())
        {
            using HttpClient client = before.CreateClient();
            await AssertOpenAsync(client);
        }

        DirectoryInfo empty = Directory.CreateTempSubdirectory("masara-no-ledger-");
        try
        {
            await using WebApplicationFactory<Program> host = AnotherStart(b => b.UseSetting("ErasureLedger:Root", empty.FullName));
            using HttpClient client = host.CreateClient();
            await AssertClosedAsync(client, "The erasure ledger is not there");
            Assert.Empty(empty.GetFileSystemInfos());
        }
        finally
        {
            empty.Delete(recursive: true);
        }
    }

    private WebApplicationFactory<Program> AnotherStart(Action<IWebHostBuilder>? with = null) => Factory.WithWebHostBuilder(b => with?.Invoke(b));

    private static async Task<(HttpStatusCode Status, string Text)> HealthAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url("/health"));
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>The host is alive, so its health answers 200, and says why the rest does not.</summary>
    /// <param name="ids">Anybody can ask for the health, so it names none of these.</param>
    private static async Task AssertClosedAsync(HttpClient client, string because, params Guid[] ids)
    {
        HttpResponseMessage refused = await client.GetAsync(TestApi.Url(Me));
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "platform.closed"), (refused.StatusCode, await refused.CodeAsync()));
        (HttpStatusCode status, string text) = await HealthAsync(client);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.StartsWith("Degraded", text, StringComparison.Ordinal);
        Assert.Contains(because, text, StringComparison.Ordinal);
        Assert.All(ids, id => Assert.DoesNotContain(id.ToString(), text, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task AssertOpenAsync(HttpClient client)
    {
        Assert.Equal((HttpStatusCode.OK, "Healthy"), await HealthAsync(client));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(TestApi.Url(Me))).StatusCode);
    }

    private static async Task UntilOpenAsync(HttpClient client)
    {
        for (int i = 0; (await HealthAsync(client)).Text is { } text && text != "Healthy"; i++)
        {
            Assert.True(i < 200, text);
            await Task.Delay(50);
        }

        await AssertOpenAsync(client);
    }

    private async Task UntilWaitingAsync(int requests)
    {
        for (int i = 0; await Factory.WaitingRequestsAsync() < requests; i++)
        {
            Assert.True(i < 200, "The erasure did not wait.");
            await Task.Delay(50);
        }
    }

    private static async Task HoldAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid student)
    {
        await using NpgsqlCommand hold = new("select 1 from students.students where \"Id\" = @id for update", connection, transaction);
        hold.Parameters.AddWithValue("id", student);
        await hold.ExecuteNonQueryAsync();
    }

    /// <summary>As the timer does, which is off in tests.</summary>
    private static async Task RunLedgerJobAsync(WebApplicationFactory<Program> host)
    {
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        IPeriodicJob job = scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == "students.erasure-ledger");
        Assert.True(job.RunsWhileClosed);
        await job.RunAsync(CancellationToken.None);
    }

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A transaction of this server that has ended, as the ledger names it.</summary>
    private async Task<(string Database, string Transaction)> TransactionAsync(bool commit)
    {
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        await using NpgsqlCommand command = new("""
            select (select system_identifier::text from pg_control_system()) || ':' || left(pg_walfile_name(pg_current_wal_insert_lsn()), 8) || ' ' || pg_current_xact_id()::text
            """, connection, transaction);
        string[] named = ((string)(await command.ExecuteScalarAsync())!).Split(' ');
        await (commit ? transaction.CommitAsync() : transaction.RollbackAsync());
        return (named[0], named[1]);
    }

    /// <summary>What an API leaves that ended right after it wrote the entry. Answers with the file.</summary>
    private async Task<string> PendingAsync(Guid student, (string Database, string Transaction) of)
    {
        string path = Path.Combine(Factory.LedgerFolder, $"{Guid.CreateVersion7()}.pending");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new
        {
            studentId = student, rest = true, medical = true, erasedOn = DateOnly.FromDateTime(Factory.Clock.GetUtcNow().UtcDateTime), erasedAgainOn = (DateOnly?)null, database = of.Database, transaction = of.Transaction,
        }));
        return path;
    }

    private sealed class Cause
    {
        public bool IsThere { get; set; }
    }

    /// <summary>The last module, failing as long as the cause is there.</summary>
    private sealed class SometimesBroken(Cause cause) : IStudentEraser
    {
        public int Order => 100;

        public Task EraseAsync(StudentErasure erasure, CancellationToken ct) =>
            cause.IsThere ? throw new InvalidOperationException("Broken by the test.") : Task.CompletedTask;
    }
}
