using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using BuildingBlocks.Outbox;
using Catalog.Domain.AgeRanges;
using Catalog.Domain.Checklists;
using Catalog.Domain.OwnText;
using Catalog.Domain.Services;
using Catalog.Domain.SessionForms;
using Catalog.Domain.StandardSet;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

/// <summary>
/// The Catalog module's only DbContext, owning the <c>catalog</c> schema: the shared definition tables
/// (<c>definitions</c>, <c>definition_links</c>, <c>definition_revisions</c>) and the module's own tables. The shared
/// outbox and audit tables are mapped so writes and their audit rows commit together, but are excluded from these
/// migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public const string Schema = "catalog";

    public DbSet<ReferenceDefinition> Definitions => Set<ReferenceDefinition>();
    public DbSet<DefinitionLink> DefinitionLinks => Set<DefinitionLink>();
    public DbSet<BranchService> BranchServices => Set<BranchService>();
    public DbSet<StandardSetEntry> StandardSetEntries => Set<StandardSetEntry>();
    public DbSet<OwnTextObjective> OwnTextObjectives => Set<OwnTextObjective>();
    public DbSet<DefaultTemplate> DefaultTemplates => Set<DefaultTemplate>();
    public DbSet<ChecklistVersion> ChecklistVersions => Set<ChecklistVersion>();
    public DbSet<SessionFormVersion> SessionFormVersions => Set<SessionFormVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("btree_gist");
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ConfigureDefinitions();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
