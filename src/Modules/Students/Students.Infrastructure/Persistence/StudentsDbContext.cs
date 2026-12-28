using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;
using Students.Domain.Enrolments;
using Students.Domain.Erasure;
using Students.Domain.Families;
using Students.Domain.Lists;
using Students.Domain.Scores;
using Students.Domain.Students;

namespace Students.Infrastructure.Persistence;

/// <summary>
/// The Students module's only DbContext, owning the <c>students</c> schema (students plan). The shared outbox and
/// audit tables are mapped so writes and their audit rows commit together, but are excluded from these migrations
/// (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class StudentsDbContext(DbContextOptions<StudentsDbContext> options) : DbContext(options)
{
    public const string Schema = "students";

    public DbSet<Nationality> Nationalities => Set<Nationality>();
    public DbSet<EducationLevel> EducationLevels => Set<EducationLevel>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<StudentPreviousSchool> PreviousSchools => Set<StudentPreviousSchool>();
    public DbSet<StudentSuspension> Suspensions => Set<StudentSuspension>();
    public DbSet<StudentGuardian> Guardians => Set<StudentGuardian>();
    public DbSet<Family> Families => Set<Family>();
    public DbSet<StudentRelative> Relatives => Set<StudentRelative>();
    public DbSet<Enrolment> Enrolments => Set<Enrolment>();
    public DbSet<MasteryLevel> MasteryLevels => Set<MasteryLevel>();
    public DbSet<GeneralGrade> GeneralGrades => Set<GeneralGrade>();
    public DbSet<SubjectScore> Scores => Set<SubjectScore>();
    public DbSet<SubjectTermLevel> TermLevels => Set<SubjectTermLevel>();
    public DbSet<YearResult> YearResults => Set<YearResult>();
    public DbSet<AnonymousStudent> AnonymousStudents => Set<AnonymousStudent>();
    public DbSet<AnonymousEnrolment> AnonymousEnrolments => Set<AnonymousEnrolment>();
    public DbSet<AnonymousMark> AnonymousMarks => Set<AnonymousMark>();
    public DbSet<AnonymousYearResult> AnonymousYearResults => Set<AnonymousYearResult>();
    public DbSet<StudentErasureRecord> Erasures => Set<StudentErasureRecord>();
    public DbSet<ErasureRequest> ErasureRequests => Set<ErasureRequest>();
    public DbSet<ErasureMessage> ErasureMessages => Set<ErasureMessage>();
    public DbSet<ErasureHold> ErasureHolds => Set<ErasureHold>();
    public DbSet<StudentFileChange> FileChanges => Set<StudentFileChange>();
    public DbSet<ErasureYearNotice> ErasureYearNotices => Set<ErasureYearNotice>();
    public DbSet<ErasureLedgerMark> ErasureLedgerMarks => Set<ErasureLedgerMark>();
    public DbSet<FileToDelete> FilesToDelete => Set<FileToDelete>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(StudentsDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
