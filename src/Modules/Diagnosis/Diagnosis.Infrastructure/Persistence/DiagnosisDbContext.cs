using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Diagnosis.Domain.Definitions;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure.Persistence;

/// <summary>
/// The Diagnosis module's only DbContext, owning the <c>diagnosis</c> schema (Diagnosis v2 step 1, database.md §1).
/// The shared outbox and audit tables are mapped so writes and their audit rows commit together, but are excluded from
/// these migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class DiagnosisDbContext(DbContextOptions<DiagnosisDbContext> options) : DbContext(options)
{
    public const string Schema = "diagnosis";

    /// <summary>Numbers the system codes of classifications (<c>CLS-000001</c>, O6).</summary>
    public const string ClassificationCodeSequence = "classification_code_seq";

    public DbSet<DiagnosisCategory> Categories => Set<DiagnosisCategory>();
    public DbSet<DiagnosisDefinition> Diagnoses => Set<DiagnosisDefinition>();
    public DbSet<DiagnosisClassification> Classifications => Set<DiagnosisClassification>();
    public DbSet<SeedMarker> SeedMarkers => Set<SeedMarker>();

    /// <summary>The next classification system code.</summary>
    public async Task<string> NextClassificationCodeAsync(CancellationToken ct)
    {
        long next = await Database.SqlQueryRaw<long>($"SELECT nextval('{Schema}.{ClassificationCodeSequence}') AS \"Value\"").SingleAsync(ct);
        return $"CLS-{next:000000}";
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasSequence<long>(ClassificationCodeSequence);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DiagnosisDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}

/// <summary>A one-time data seed that ran, so a seeded row the users deleted is not seeded again.</summary>
internal sealed class SeedMarker
{
    public string Key { get; set; } = null!;
    public DateTimeOffset AppliedAt { get; set; }
}
