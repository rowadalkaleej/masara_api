using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure.Persistence;

/// <summary>
/// The Diagnosis module's only DbContext, owning the <c>diagnosis</c> schema, which has no tables yet. The shared
/// outbox and audit tables are mapped so writes and their audit rows commit together, but are excluded from these
/// migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class DiagnosisDbContext(DbContextOptions<DiagnosisDbContext> options) : DbContext(options)
{
    public const string Schema = "diagnosis";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DiagnosisDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
