using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using BuildingBlocks.Outbox;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Microsoft.EntityFrameworkCore;

namespace Education.Infrastructure.Persistence;

/// <summary>
/// The Education module's only DbContext, owning the <c>education</c> schema: the shared definition tables
/// (<c>definitions</c>, <c>definition_links</c>, <c>definition_revisions</c>) and the module's own tables. The shared
/// outbox and audit tables are mapped so writes and their audit rows commit together, but are excluded from these
/// migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class EducationDbContext(DbContextOptions<EducationDbContext> options) : DbContext(options)
{
    public const string Schema = "education";

    public DbSet<ReferenceDefinition> Definitions => Set<ReferenceDefinition>();
    public DbSet<DefinitionLink> DefinitionLinks => Set<DefinitionLink>();
    public DbSet<AcademicYear> AcademicYears => Set<AcademicYear>();
    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();
    public DbSet<BranchAcademicYear> BranchYears => Set<BranchAcademicYear>();
    public DbSet<GradeSubject> GradeSubjects => Set<GradeSubject>();
    public DbSet<GradeSubjectPeriod> GradeSubjectPeriods => Set<GradeSubjectPeriod>();
    public DbSet<BranchOffering> Offerings => Set<BranchOffering>();
    public DbSet<Facility> Facilities => Set<Facility>();
    public DbSet<Group> Groups => Set<Group>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("btree_gist");
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ConfigureDefinitions();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EducationDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
