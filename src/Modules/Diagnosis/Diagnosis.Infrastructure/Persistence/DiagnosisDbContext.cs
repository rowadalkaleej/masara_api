using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Diagnosis.Domain.Definitions;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure.Persistence;

/// <summary>
/// The Diagnosis module's only DbContext, owning the <c>diagnosis</c> schema (diagnosis plan, database.md). The shared
/// outbox and audit tables are mapped so writes and their audit rows commit together, but are excluded from these
/// migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class DiagnosisDbContext(DbContextOptions<DiagnosisDbContext> options) : DbContext(options)
{
    public const string Schema = "diagnosis";

    public DbSet<DiagnosisCategory> Categories => Set<DiagnosisCategory>();
    public DbSet<DiagnosisDefinition> Diagnoses => Set<DiagnosisDefinition>();
    public DbSet<NoorCategory> NoorCategories => Set<NoorCategory>();
    public DbSet<AssessmentInstrument> Instruments => Set<AssessmentInstrument>();
    public DbSet<DiagnosisMetric> Metrics => Set<DiagnosisMetric>();
    public DbSet<CareTeamMember> CareTeam => Set<CareTeamMember>();
    public DbSet<StudentDiagnosis> StudentDiagnoses => Set<StudentDiagnosis>();
    public DbSet<DiagnosisStatusChange> StatusChanges => Set<DiagnosisStatusChange>();
    public DbSet<DiagnosisAttachment> Attachments => Set<DiagnosisAttachment>();
    public DbSet<DisabilityProfile> Profiles => Set<DisabilityProfile>();
    public DbSet<Evaluation> Evaluations => Set<Evaluation>();
    public DbSet<EvaluationSection> Sections => Set<EvaluationSection>();
    public DbSet<EvaluationItem> Items => Set<EvaluationItem>();
    public DbSet<SeedMarker> SeedMarkers => Set<SeedMarker>();
    public DbSet<Domain.Discipline> Disciplines => Set<Domain.Discipline>();
    public DbSet<Domain.EvaluationType> EvaluationTypes => Set<Domain.EvaluationType>();
    public DbSet<Domain.RatingLevel> RatingLevels => Set<Domain.RatingLevel>();
    public DbSet<Domain.RatingSettings> RatingSettings => Set<Domain.RatingSettings>();
    public DbSet<Domain.DomainDiscipline> DomainDisciplines => Set<Domain.DomainDiscipline>();
    public DbSet<DiagnosisSubtype> Subtypes => Set<DiagnosisSubtype>();
    public DbSet<SeverityScale> SeverityScales => Set<SeverityScale>();
    public DbSet<ReportField> ReportFields => Set<ReportField>();
    public DbSet<ReportFieldOption> ReportFieldOptions => Set<ReportFieldOption>();
    public DbSet<StudentSubtype> StudentSubtypes => Set<StudentSubtype>();
    public DbSet<StudentSeverity> StudentSeverities => Set<StudentSeverity>();
    public DbSet<StudentFieldValue> StudentFieldValues => Set<StudentFieldValue>();
    public DbSet<StudentFieldOption> StudentFieldOptions => Set<StudentFieldOption>();
    public DbSet<StudentDiagnosisPart> StudentParts => Set<StudentDiagnosisPart>();
    public DbSet<EvaluationAnswer> Answers => Set<EvaluationAnswer>();
    public DbSet<EvaluationItemSource> ItemSources => Set<EvaluationItemSource>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DiagnosisDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}

/// <summary>A one-time data seed that ran (the starter catalogue on existing databases, A9).</summary>
internal sealed class SeedMarker
{
    public string Key { get; set; } = null!;
    public DateTimeOffset AppliedAt { get; set; }
}
