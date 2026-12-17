using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using BuildingBlocks.Outbox;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Domain.Structure;
using Education.Domain.Teaching;
using Microsoft.EntityFrameworkCore;

namespace Education.Infrastructure.Persistence;

/// <summary>
/// The Education module's only DbContext, owning the <c>education</c> schema: stages, grades, subjects and programs
/// (one table each) and the module's other tables. The shared
/// outbox and audit tables are mapped so writes and their audit rows commit together, but are excluded from these
/// migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class EducationDbContext(DbContextOptions<EducationDbContext> options) : DbContext(options)
{
    public const string Schema = "education";

    public DbSet<EducationDefinition> Structure => Set<EducationDefinition>();
    public DbSet<Stage> Stages => Set<Stage>();
    public DbSet<Grade> Grades => Set<Grade>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<Specialization> Specializations => Set<Specialization>();
    public DbSet<Program> Programs => Set<Program>();
    public DbSet<ProgramStage> ProgramStages => Set<ProgramStage>();
    public DbSet<ProgramGrade> ProgramGrades => Set<ProgramGrade>();
    public DbSet<ProgramSubject> ProgramSubjects => Set<ProgramSubject>();
    public DbSet<ProgramDiagnosisCategory> ProgramDiagnosisCategories => Set<ProgramDiagnosisCategory>();
    public DbSet<ProgramSpecialization> ProgramSpecializations => Set<ProgramSpecialization>();
    public DbSet<GroupDiagnosisCategory> GroupDiagnosisCategories => Set<GroupDiagnosisCategory>();
    public DbSet<DefinitionSeedMarker> SeedMarkers => Set<DefinitionSeedMarker>();
    public DbSet<AcademicYear> AcademicYears => Set<AcademicYear>();
    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();
    public DbSet<GradeSubject> GradeSubjects => Set<GradeSubject>();
    public DbSet<GradeSubjectPeriod> GradeSubjectPeriods => Set<GradeSubjectPeriod>();
    public DbSet<GradeSubjectComponent> GradeSubjectComponents => Set<GradeSubjectComponent>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<TeacherSubject> TeacherSubjects => Set<TeacherSubject>();
    public DbSet<TeacherGrade> TeacherGrades => Set<TeacherGrade>();
    public DbSet<TeacherSpecialization> TeacherSpecializations => Set<TeacherSpecialization>();
    public DbSet<TeacherDiagnosis> TeacherDiagnoses => Set<TeacherDiagnosis>();
    public DbSet<TeachingAssignment> TeachingAssignments => Set<TeachingAssignment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("btree_gist");
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EducationDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
