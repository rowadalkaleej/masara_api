using BuildingBlocks;
using BuildingBlocks.Files;
using BuildingBlocks.Jobs;
using Integration.Tests.Acceptance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>The attachment files of the retired Diagnosis design are deleted: the migration that drops their table
/// keeps the storage keys, and the job deletes the files and then forgets the keys.</summary>
public sealed class RetiredFilesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Upgrading_KeepsTheKeys_AndTheJobDeletesTheFiles()
    {
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        IFileStorage files = services.ServiceProvider.GetRequiredService<IFileStorage>();
        string retired = await SaveAsync(files);
        string kept = await SaveAsync(files);
        const string neverStored = "1999/01/0123456789abcdef0123456789abcdef.pdf";
        DbContext diagnosis = services.ServiceProvider.GetServices<ModuleDbContextType>()
            .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
            .Single(c => c.Model.GetDefaultSchema() == "diagnosis");
        try
        {
            // The part of the old design that held files, on a database that has not run the retirement yet.
            await diagnosis.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
            await Factory.ExecuteAsync("""
                create table diagnosis.student_diagnosis_attachments ("Id" uuid primary key, "StorageKey" character varying(300) not null)
                """);
            foreach (string key in new[] { retired, neverStored })
            {
                await Factory.ExecuteAsync(
                    "insert into diagnosis.student_diagnosis_attachments values (gen_random_uuid(), @k)", ("k", key));
            }
        }
        finally
        {
            await diagnosis.Database.MigrateAsync();
        }

        Assert.Equal(["retired_files"], await TablesAsync());
        Assert.Equal(2L, await Factory.ScalarAsync<long>("select count(*) from diagnosis.retired_files"));

        await RunJobAsync();

        Assert.Null(await files.OpenReadAsync(retired));
        Assert.Empty(await TablesAsync());
        StoredFile? other = await files.OpenReadAsync(kept);
        Assert.NotNull(other);
        await other.Content.DisposeAsync();

        // Nothing is left to do, and a database that never had attachments looks the same.
        await RunJobAsync();
        await files.DeleteAsync(kept);
    }

    private static async Task<string> SaveAsync(IFileStorage files)
    {
        using MemoryStream content = new("%PDF-1.7"u8.ToArray());
        return await files.SaveAsync(content, "application/pdf");
    }

    private async Task RunJobAsync()
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == "diagnosis.retired-files").RunAsync(CancellationToken.None);
    }

    /// <summary>The tables of the old design's files; the new design's tables are beside them.</summary>
    private Task<string[]> TablesAsync() => Factory.ScalarAsync<string[]>("""
        select coalesce(array_agg(table_name::text), '{}') from information_schema.tables
        where table_schema = 'diagnosis' and table_name in ('retired_files', 'student_diagnosis_attachments')
        """);
}
