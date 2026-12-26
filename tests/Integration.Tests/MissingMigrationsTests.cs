using BuildingBlocks;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests;

/// <summary>Every registered DbContext has migrations for its whole model. When a module that has migrations lacks one, the
/// host already refuses to start and every test fails with EF Core's message. A module without any migrations is skipped at
/// start-up (<c>DatabaseMigrator</c>), so only this test finds it.</summary>
[Collection(ApiCollection.Name)]
public sealed class MissingMigrationsTests(ApiFactory factory)
{
    [Fact]
    public void EveryContext_HasMigrationsForItsWholeModel()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IServiceProvider services = scope.ServiceProvider;
        DbContext[] contexts =
        [
            services.GetRequiredService<SharedDbContext>(),
            .. services.GetServices<ModuleDbContextType>().Select(m => (DbContext)services.GetRequiredService(m.ContextType)),
        ];

        Assert.Empty(WithoutAMigration(contexts));
    }

    [Fact]
    public void AContextWithoutAnyMigrations_IsFound()
    {
        using NoMigrations context = new(new DbContextOptionsBuilder<NoMigrations>().UseNpgsql("Host=unused").Options);

        Assert.Equal([nameof(NoMigrations)], WithoutAMigration([context]));
    }

    /// <summary>Compares each model with the snapshot of its last migration; no database is contacted.</summary>
    private static IEnumerable<string> WithoutAMigration(IEnumerable<DbContext> contexts) =>
        contexts.Where(c => c.Database.HasPendingModelChanges()).Select(c => c.GetType().Name);

    private sealed class Row
    {
        public Guid Id { get; set; }
    }

    private sealed class NoMigrations(DbContextOptions<NoMigrations> options) : DbContext(options)
    {
        public DbSet<Row> Rows => Set<Row>();
    }
}
