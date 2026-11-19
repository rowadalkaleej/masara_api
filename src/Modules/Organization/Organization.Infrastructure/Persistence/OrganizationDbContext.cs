using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;
using Organization.Domain.Branches;
using Organization.Domain.Companies;

namespace Organization.Infrastructure.Persistence;

/// <summary>
/// The Organization module's only DbContext. It owns the <c>organization</c> schema and nothing else; other modules
/// never read these tables (they go through <c>Organization.Contracts</c>). The shared outbox and audit tables
/// are mapped so this context can write to them in the same transaction, but are excluded from its
/// migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class OrganizationDbContext(DbContextOptions<OrganizationDbContext> options) : DbContext(options)
{
    public const string Schema = "organization";

    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Branch> Branches => Set<Branch>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OrganizationDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
