using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Configuration.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Configuration.Infrastructure.Persistence;

/// <summary>
/// The Configuration module's only DbContext. It owns the <c>configuration</c> schema and nothing else; other modules
/// never read these tables (they go through <c>Configuration.Contracts</c>). The shared outbox and audit tables
/// are mapped so this context can write to them in the same transaction, but are excluded from its
/// migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class ConfigurationDbContext(DbContextOptions<ConfigurationDbContext> options) : DbContext(options)
{
    public const string Schema = "configuration";

    public DbSet<SettingDefinition> Definitions => Set<SettingDefinition>();
    public DbSet<SettingValue> Values => Set<SettingValue>();
    public DbSet<SettingChange> Changes => Set<SettingChange>();
    public DbSet<GuardianPortalChange> GuardianPortalChanges => Set<GuardianPortalChange>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ConfigurationDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
