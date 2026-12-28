using BuildingBlocks;
using Integration.Tests.Acceptance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Erasure;

/// <summary>The migration adds the day of the last backup to the texts after an approval that are there already, also to one in the school's own words, and to no other
/// text. It runs on a database of the test's own.</summary>
public sealed class BackupDayUpgradeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Before = "20261226202250_NotificationsOfAStudent";
    private const string Ar = " تُحذف آخر نسخة احتياطية ما زالت تحتوي على البيانات المحذوفة في موعد أقصاه {backupDay}.";
    private const string En = " Backups that still hold the erased data are deleted by {backupDay} at the latest.";

    [Fact]
    public async Task TheTextsAfterAnApproval_NameTheDay_AndKeepTheirWords() =>
        await Factory.WithOwnDatabaseAsync(async connection =>
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", connection));
            await using AsyncServiceScope services = host.Services.CreateAsyncScope();
            DbContext notifications = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                .Single(c => c.Model.GetDefaultSchema() == "notifications");
            string seeded = await TextsAsync();

            await notifications.GetService<IMigrator>().MigrateAsync(Before);
            Assert.DoesNotContain("{backupDay}", await TextsAsync(), StringComparison.Ordinal);
            await RunAsync("update notifications.templates set \"BodyAr\" = 'نصنا', \"BodyEn\" = 'Our words.' where \"Key\" = 'students.erasure_approved'");
            await notifications.Database.MigrateAsync();

            Assert.Equal(["نصنا" + Ar + "|Our words." + En], (await TextsAsync("students.erasure_approved")).Split('\n').Distinct());
            // The other one ends as the seeder writes it now.
            string[] kept = [.. (await TextsAsync("students.erasure_approved_medical_kept")).Split('\n')];
            Assert.All(kept, text => Assert.Contains(text, seeded, StringComparison.Ordinal));
            Assert.All(kept, text => Assert.EndsWith(En, text, StringComparison.Ordinal));
            Assert.DoesNotContain("{backupDay}", await TextsAsync("students.erasure_refused"), StringComparison.Ordinal);

            async Task RunAsync(string sql)
            {
                await using NpgsqlConnection open = new(connection);
                await open.OpenAsync();
                await using NpgsqlCommand command = new(sql, open);
                await command.ExecuteNonQueryAsync();
            }

            async Task<string> TextsAsync(string? key = null)
            {
                await using NpgsqlConnection open = new(connection);
                await open.OpenAsync();
                await using NpgsqlCommand command = new("""
                    select string_agg("BodyAr" || '|' || "BodyEn", E'\n' order by "Key", "Channel") from notifications.templates where @key = '' or "Key" = @key
                    """, open);
                command.Parameters.AddWithValue("key", key ?? string.Empty);
                return (string)(await command.ExecuteScalarAsync())!;
            }
        });
}
