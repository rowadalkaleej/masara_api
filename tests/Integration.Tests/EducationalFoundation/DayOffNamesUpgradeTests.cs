using BuildingBlocks;
using Integration.Tests.Acceptance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.EducationalFoundation;

/// <summary>A Day off had one name. The migration keeps it as the Arabic one and copies it to the English one, and the way back keeps the Arabic one. The one after it
/// knows each Day off as off since it was added. They run on a database of the test's own.</summary>
public sealed class DayOffNamesUpgradeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Before = "20261224061709_BranchCalendarSettings";

    [Fact]
    public async Task TheNameOfADayOff_BecomesBothNames() =>
        await Factory.WithOwnDatabaseAsync(async connection =>
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", connection));
            await using AsyncServiceScope services = host.Services.CreateAsyncScope();
            DbContext education = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                .Single(c => c.Model.GetDefaultSchema() == "education");
            await education.GetService<IMigrator>().MigrateAsync(Before);
            await education.Database.ExecuteSqlRawAsync("""
                insert into education.days_off ("Id", "BranchId", "Name", "StartDate", "EndDate", "CreatedAt")
                values (gen_random_uuid(), gen_random_uuid(), 'اليوم الوطني', '2026-09-23', '2026-09-23', now())
                """);

            await education.Database.MigrateAsync();
            Assert.Equal("[]", await ReadAsync("\"AddedLater\"::text"));
            Assert.Equal("اليوم الوطني|اليوم الوطني", await ReadAsync("concat(\"NameAr\", '|', \"NameEn\")"));

            // No name is added later without both.
            Assert.Equal("NO NO", await ScalarAsync("""
                select string_agg(is_nullable, ' ') from information_schema.columns
                where table_schema = 'education' and table_name = 'days_off' and column_name in ('NameAr', 'NameEn') and column_default is null
                """));

            await education.Database.ExecuteSqlRawAsync("""update education.days_off set "NameEn" = 'National Day'""");
            await education.GetService<IMigrator>().MigrateAsync(Before);
            Assert.Equal("اليوم الوطني", await ReadAsync("\"Name\""));

            Task<string> ReadAsync(string what) => ScalarAsync($"select {what} from education.days_off");

            async Task<string> ScalarAsync(string sql)
            {
                await using NpgsqlConnection open = new(connection);
                await open.OpenAsync();
                await using NpgsqlCommand command = new(sql, open);
                return (string)(await command.ExecuteScalarAsync())!;
            }
        });
}
