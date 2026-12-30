using System.Net;
using BuildingBlocks;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Identity;

/// <summary>The migration marks the accounts that were made for a guardian, and those alone: the same that get the mark when they are made today. Its way back
/// takes only what it made, and after it the way up finds the same marks. The accounts are made by the API, and then their rows go to a database of the
/// test's own, as it was before.</summary>
public sealed class GuardianAccountsUpgradeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Before = "20261229100337_SupervisorAppointments";
    private const string Students = "/api/v1/students";

    /// <param name="lost">What the database no longer has when it is upgraded. Security events are pruned, and an erasure clears the paths with the id of the student. Either source is enough.</param>
    [Theory]
    [InlineData("select 1")]
    [InlineData("delete from identity.security_events")]
    [InlineData("delete from shared.audit_logs")]
    [InlineData("""delete from identity.security_events; update shared.audit_logs set request_path = null where request_path ~ '[0-9a-f]{8}-'""")]
    public async Task TheAccountsOfGuardians_AreMarked_AndNoOther_AlsoOnceMoreAfterTheWayBack(string lost)
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid child = (await StudentFileTests.RegisterWithGuardianAsync(
            ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000801")).GetProperty("id").GetGuid();
        Guid father = await Factory.ScalarAsync<Guid>("select \"UserId\" from students.student_guardians where \"StudentId\" = @id", ("id", child));
        Guid mother = await GuardianAsync(ahmed, child, "802");
        Guid takenOff = await GuardianAsync(ahmed, child, "803");
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Students}/{child}/parents/{takenOff}", null, HttpStatusCode.NoContent);
        Guid nowTeacher = await GuardianAsync(ahmed, child, "804");
        Assert.True((await AssignAsync(ahmed, nowTeacher, await Factory.RoleIdAsync("teacher"), Riyadh)).IsSuccessStatusCode);
        // They hold the Parent role too, and are of the staff.
        Guid huda = await CreateUserAsync(ahmed, "huda", "teacher", Riyadh);
        await FamilyTests.AddGuardianAsync(ahmed, child, new { userId = huda, link = new { relation = "Aunt", hasAccess = true } });
        Guid reem = await CreateUserAsync(ahmed, "reem", "teacher", Riyadh);

        Guid[] all = [father, mother, takenOff, nowTeacher, huda, reem];
        HashSet<Guid> guardians = [father, mother, takenOff, nowTeacher];
        const string marked = "select coalesce(array_agg(\"Id\"), '{}') from identity.users where \"MadeForGuardian\"";
        const string withoutMark = """select jsonb_agg(to_jsonb(u) - 'MadeForGuardian' order by u."Id")::text from identity.users u""";
        const string schema = """
            select array_agg(part order by part collate "C") from (
                select table_name || '.' || column_name as part from information_schema.columns where table_schema = 'identity'
                union all select indexname from pg_indexes where schemaname = 'identity') parts
            """;
        Assert.Equal(guardians, (await Factory.ScalarAsync<Guid[]>(marked)).ToHashSet());
        string users = await RowsAsync("identity.users", "\"Id\"");
        string events = await RowsAsync("identity.security_events", "\"TargetUserId\"");
        string log = await RowsAsync("shared.audit_logs", "(coalesce(new_values, old_values) ->> 'UserId')::uuid", "or entity_id = any(select unnest(@ids)::text)");

        await Factory.WithOwnDatabaseAsync(async connection =>
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", connection));
            await using AsyncServiceScope services = host.Services.CreateAsyncScope();
            DbContext identity = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                .Single(c => c.Model.GetDefaultSchema() == "identity");
            IMigrator migrator = identity.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);

            await using NpgsqlConnection open = new(connection);
            await open.OpenAsync();
            await using NpgsqlCommand fill = new($"""
                insert into identity.users select * from jsonb_populate_recordset(null::identity.users, @users::jsonb);
                insert into identity.security_events select * from jsonb_populate_recordset(null::identity.security_events, @events::jsonb);
                insert into shared.audit_logs select * from jsonb_populate_recordset(null::shared.audit_logs, @log::jsonb);
                {lost};
                """, open);
            fill.Parameters.AddWithValue("users", users);
            fill.Parameters.AddWithValue("events", events);
            fill.Parameters.AddWithValue("log", log);
            await fill.ExecuteNonQueryAsync();

            await identity.Database.MigrateAsync();
            await AssertUpgradedAsync();

            // The way back, with rows in all that it takes away. Up again, only the erased accounts are not there any more.
            Assert.Equal(2L, await ReadAsync<long>("""
                with erased as (insert into identity.erased_accounts select gen_random_uuid(), now() from generate_series(1, 2) returning 1) select count(*) from erased
                """));
            string[] made = await ReadAsync<string[]>(schema);
            string accounts = await ReadAsync<string>(withoutMark);
            await migrator.MigrateAsync(Before);
            string[] left = await ReadAsync<string[]>(schema);
            Assert.Equal(["PK_erased_accounts", "erased_accounts.ErasedAt", "erased_accounts.Id", "users.MadeForGuardian"], made.Except(left));
            Assert.Empty(left.Except(made));
            Assert.Equal(accounts, await ReadAsync<string>(withoutMark));

            await identity.Database.MigrateAsync();
            await AssertUpgradedAsync();

            async Task AssertUpgradedAsync()
            {
                Assert.Equal(guardians, (await ReadAsync<Guid[]>(marked)).ToHashSet());
                Assert.Equal(0L, await ReadAsync<long>("select count(*) from identity.erased_accounts"));
            }

            async Task<T> ReadAsync<T>(string sql)
            {
                await using NpgsqlCommand read = new(sql, open);
                return (T)(await read.ExecuteScalarAsync())!;
            }
        });

        Task<string> RowsAsync(string table, string user, string or = "") =>
            Factory.ScalarAsync<string>($"select coalesce(jsonb_agg(to_jsonb(t)), '[]')::text from {table} t where {user} = any(@ids) {or}", ("ids", all));
    }

    private static async Task<Guid> GuardianAsync(HttpClient client, Guid child, string number) =>
        (await FamilyTests.AddGuardianAsync(client, child, new
        {
            parent = FamilyTests.Father($"2000000{number}", $"0502222{number}", $"g{number}@parents.test"),
            link = new { relation = "Mother", hasAccess = false },
        })).GetProperty("userId").GetGuid();
}
