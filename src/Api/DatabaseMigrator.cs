using BuildingBlocks;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Microsoft.EntityFrameworkCore;

namespace Api;

/// <summary>
/// Applies migrations at start-up when <c>Database:MigrateOnStartup</c> is true (development and tests).
/// Production never migrates on start-up; the deployment pipeline runs migration bundles instead.
/// Order follows <see cref="ModuleDependencyOrder.SchemaOrder"/>: <c>shared</c> first, then each module, so
/// a cross-schema foreign key always points at a table that already exists.
/// </summary>
internal static class DatabaseMigrator
{
    public const string EnabledKey = "Database:MigrateOnStartup";

    public static async Task MigrateAsync(IServiceProvider services, CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IServiceProvider sp = scope.ServiceProvider;

        await sp.GetRequiredService<SharedDbContext>().Database.MigrateAsync(ct);

        IEnumerable<DbContext> moduleContexts = sp.GetServices<ModuleDbContextType>()
            .Select(t => (DbContext)sp.GetRequiredService(t.ContextType))
            .OrderBy(c => SchemaIndex(c.Model.GetDefaultSchema()));

        foreach (DbContext context in moduleContexts)
        {
            // A module with no migrations yet has nothing to apply (and nothing it owns in the database).
            if (context.Database.GetMigrations().Any())
            {
                await context.Database.MigrateAsync(ct);
            }
        }
    }

    private static int SchemaIndex(string? schema)
    {
        int index = ModuleDependencyOrder.SchemaOrder.ToList().IndexOf(schema ?? string.Empty);
        return index < 0
            ? throw new InvalidOperationException($"Schema '{schema}' is not listed in ModuleDependencyOrder.SchemaOrder.")
            : index;
    }
}
