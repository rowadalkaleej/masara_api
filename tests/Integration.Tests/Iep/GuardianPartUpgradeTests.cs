using System.Text.Json;
using BuildingBlocks;
using Integration.Tests.Diagnosis;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 90: the migration takes the part "Photos, videos and files" out of the IEPs and their history, and leaves the other parts. That of the
/// catalog does it for the templates. It runs on a database of the test's own.</summary>
public sealed class GuardianPartUpgradeTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string Before = "20261228234644_SessionsToReschedule";

    [Fact]
    public async Task ThePart_LeavesTheStoredRows_AndTheOthersStay()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ActivateAsync(w, await DraftAsync(w));
        string iep = await Factory.ScalarAsync<string>("""select to_jsonb(i)::text from iep.ieps i""");
        string line = await Factory.ScalarAsync<string>("""select to_jsonb(h)::text from iep.iep_history h where "Changes"::text like '%guardianView%' limit 1""");

        await Factory.WithOwnDatabaseAsync(async connection =>
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", connection));
            await using AsyncServiceScope services = host.Services.CreateAsyncScope();
            DbContext ieps = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                .Single(c => c.Model.GetDefaultSchema() == "iep");
            await ieps.GetService<IMigrator>().MigrateAsync(Before);

            await RunAsync(
                """
                set session_replication_role = replica;
                insert into iep.ieps select * from jsonb_populate_record(null::iep.ieps, @iep::jsonb);
                insert into iep.iep_history select * from jsonb_populate_record(null::iep.iep_history, @line::jsonb);
                update iep.ieps set "GuardianSees" = array['Services', 'PhotosVideosAndFiles', 'Progress'], "GuardianView" = array['PhotosVideosAndFiles'];
                update iep.iep_history set "Changes" =
                    '[{"field":"guardianView","from":{"code":"PhotosVideosAndFiles"},"to":{"code":"Services,PhotosVideosAndFiles,Progress"}}]';
                """, ("iep", iep), ("line", line));
            await ieps.Database.MigrateAsync();

            Assert.Equal("Services,Progress|", await TextAsync(
                """select array_to_string("GuardianSees", ',') || '|' || array_to_string("GuardianView", ',') from iep.ieps"""));
            using var changes = JsonDocument.Parse(await TextAsync("""select "Changes"::text from iep.iep_history"""));
            JsonElement change = Assert.Single(changes.RootElement.EnumerateArray());
            Assert.Equal(("", "Services,Progress"), (Text(change.GetProperty("from"), "code"), Text(change.GetProperty("to"), "code")));

            async Task RunAsync(string sql, params (string Name, string Value)[] parameters)
            {
                await using NpgsqlConnection open = new(connection);
                await open.OpenAsync();
                await using NpgsqlCommand command = new(sql, open);
                foreach ((string name, string value) in parameters)
                {
                    command.Parameters.AddWithValue(name, value);
                }

                await command.ExecuteNonQueryAsync();
            }

            async Task<string> TextAsync(string sql)
            {
                await using NpgsqlConnection open = new(connection);
                await open.OpenAsync();
                await using NpgsqlCommand command = new(sql, open);
                return (string)(await command.ExecuteScalarAsync())!;
            }
        });
    }
}
