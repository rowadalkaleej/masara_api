using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Iep.Domain.Absences;
using Iep.Domain.Erasure;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Rooms;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

/// <summary>
/// The Iep module's only DbContext, owning the <c>iep</c> schema. The shared outbox and audit tables are mapped so writes
/// and their audit rows commit together, but are excluded from these migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class IepDbContext(DbContextOptions<IepDbContext> options) : DbContext(options)
{
    public const string Schema = "iep";

    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<TeacherAbsence> TeacherAbsences => Set<TeacherAbsence>();
    public DbSet<ClassSchedule> ClassSchedules => Set<ClassSchedule>();
    public DbSet<SchedulePlace> SchedulePlaces => Set<SchedulePlace>();
    public DbSet<ClassScheduleChange> ClassScheduleChanges => Set<ClassScheduleChange>();
    public DbSet<IndividualPlan> Ieps => Set<IndividualPlan>();
    public DbSet<IepGoal> Goals => Set<IepGoal>();
    public DbSet<IepPoint> Points => Set<IepPoint>();
    public DbSet<IepObjective> Objectives => Set<IepObjective>();
    public DbSet<IepObjectiveSource> ObjectiveSources => Set<IepObjectiveSource>();
    public DbSet<ObjectiveMark> ObjectiveMarks => Set<ObjectiveMark>();
    public DbSet<ReviewFlag> ReviewFlags => Set<ReviewFlag>();
    public DbSet<PresentLevel> PresentLevels => Set<PresentLevel>();
    public DbSet<SessionService> SessionServices => Set<SessionService>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<SessionResult> SessionResults => Set<SessionResult>();
    public DbSet<SessionChange> SessionChanges => Set<SessionChange>();
    public DbSet<SessionAnswer> SessionAnswers => Set<SessionAnswer>();
    public DbSet<RequiredFile> RequiredFiles => Set<RequiredFile>();
    public DbSet<SessionFile> SessionFiles => Set<SessionFile>();
    public DbSet<SessionFileOpening> SessionFileOpenings => Set<SessionFileOpening>();
    public DbSet<SessionFileRemoval> SessionFileRemovals => Set<SessionFileRemoval>();
    public DbSet<SupportService> SupportServices => Set<SupportService>();
    public DbSet<IepSuggestion> Suggestions => Set<IepSuggestion>();
    public DbSet<MedicalSupport> MedicalSupport => Set<MedicalSupport>();
    public DbSet<IepAccommodation> Accommodations => Set<IepAccommodation>();
    public DbSet<IepAccommodationSubject> AccommodationSubjects => Set<IepAccommodationSubject>();
    public DbSet<IepSessionForm> SessionForms => Set<IepSessionForm>();
    public DbSet<ClassTimetable> ClassTimetables => Set<ClassTimetable>();
    public DbSet<IepTeamMeeting> TeamMeetings => Set<IepTeamMeeting>();
    public DbSet<MeetingCopy> MeetingCopies => Set<MeetingCopy>();
    public DbSet<IepReview> Reviews => Set<IepReview>();
    public DbSet<ReviewFile> ReviewFiles => Set<ReviewFile>();
    public DbSet<IepBehaviourStrategy> BehaviourStrategies => Set<IepBehaviourStrategy>();
    public DbSet<IepHistoryEntry> History => Set<IepHistoryEntry>();
    public DbSet<ActivationReminder> ActivationReminders => Set<ActivationReminder>();
    public DbSet<EndNotice> EndNotices => Set<EndNotice>();
    public DbSet<ReassignmentNotice> ReassignmentNotices => Set<ReassignmentNotice>();
    public DbSet<LeftOpenNotice> LeftOpenNotices => Set<LeftOpenNotice>();
    public DbSet<IepPrinting> Printings => Set<IepPrinting>();
    public DbSet<IepDeletion> Deletions => Set<IepDeletion>();
    public DbSet<ReviewReminder> ReviewReminders => Set<ReviewReminder>();
    public DbSet<AccommodationLook> AccommodationLooks => Set<AccommodationLook>();
    public DbSet<ProgressReport> ProgressReports => Set<ProgressReport>();
    public DbSet<ReportOpening> ReportOpenings => Set<ReportOpening>();
    public DbSet<AnonymousIep> AnonymousIeps => Set<AnonymousIep>();
    public DbSet<AnonymousGoal> AnonymousGoals => Set<AnonymousGoal>();
    public DbSet<AnonymousObjective> AnonymousObjectives => Set<AnonymousObjective>();
    public DbSet<AnonymousSessionResult> AnonymousSessionResults => Set<AnonymousSessionResult>();
    public DbSet<KeptMedicalSupport> KeptMedicalSupport => Set<KeptMedicalSupport>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("btree_gist");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IepDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> b)
    {
        b.ToTable("rooms");
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.Name).HasMaxLength(Room.NameMaxLength).IsRequired();
        b.Property(r => r.Version).IsRowVersion().IsNotAudited();
        // ux_rooms_name (one Room per name in a branch, active or not, whatever its case) is on lower("Name"), so it is raw SQL in the migration.
        b.HasIndex(r => r.BranchId);
    }
}

/// <summary>The teacher or specialist lives in Identity's schema: referenced by id, checked in code.</summary>
internal sealed class TeacherAbsenceConfiguration : IEntityTypeConfiguration<TeacherAbsence>
{
    public void Configure(EntityTypeBuilder<TeacherAbsence> b)
    {
        b.ToTable("teacher_absences", t => t.HasCheckConstraint("ck_teacher_absences_dates", "\"EndDate\" >= \"StartDate\""));
        // ex_teacher_absences_no_overlap (one absence per person and day in a branch) is an exclusion constraint: raw SQL in the migration.
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).ValueGeneratedNever();
        b.HasIndex(a => new { a.BranchId, a.TeacherId, a.StartDate });
    }
}
