using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests;

/// <summary>Takes the catalog's schema back to an earlier migration, for a test of the upgrade from there. The test brings it
/// forward again with <c>MigrateAsync</c>, whatever happens in between.</summary>
internal static class CatalogUpgrade
{
    /// <summary>The one that cannot be undone. It changed rows and no table.</summary>
    private const string OneWay = "20261224223554_InterventionTypesBecomeServices";

    public static DbContext Context(IServiceProvider services) => services.GetServices<ModuleDbContextType>()
        .Select(t => (DbContext)services.GetRequiredService(t.ContextType))
        .Single(c => c.Model.GetDefaultSchema() == "catalog");

    /// <summary>To a migration before the one that cannot be undone. That one is only forgotten, so its rows stay changed.</summary>
    public static async Task DownToAsync(DbContext catalog, string migration)
    {
        IMigrator migrator = catalog.GetService<IMigrator>();
        await migrator.MigrateAsync(OneWay);
        await catalog.Database.ExecuteSqlRawAsync(catalog.GetService<IHistoryRepository>().GetDeleteScript(OneWay));
        await migrator.MigrateAsync(migration);
    }
}
