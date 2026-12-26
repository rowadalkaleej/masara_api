using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Diagnosis.Domain.CareTeam;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.GuardianView;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Referrals;
using Diagnosis.Domain.Sections;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure.Persistence;

/// <summary>A section somebody was given to fill, with the student it is about.</summary>
internal sealed class GivenSection
{
    public required DiagnosisSection Section { get; init; }
    public required Guid StudentId { get; init; }
}

/// <summary>
/// The Diagnosis module's only DbContext, owning the <c>diagnosis</c> schema. The shared
/// outbox and audit tables are mapped so writes and their audit rows commit together, but are excluded from these
/// migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class DiagnosisDbContext(DbContextOptions<DiagnosisDbContext> options) : DbContext(options)
{
    public const string Schema = "diagnosis";

    public DbSet<Referral> Referrals => Set<Referral>();

    public DbSet<EducationalDiagnosis> EducationalDiagnoses => Set<EducationalDiagnosis>();

    public DbSet<ConsentOnFile> Consents => Set<ConsentOnFile>();

    public DbSet<ConsentOpening> ConsentOpenings => Set<ConsentOpening>();

    public DbSet<ReviewReminder> ReviewReminders => Set<ReviewReminder>();

    public DbSet<ReDiagnosisDueDate> ReDiagnosisDueDates => Set<ReDiagnosisDueDate>();

    public DbSet<ReDiagnosisReminder> ReDiagnosisReminders => Set<ReDiagnosisReminder>();

    public DbSet<MedicalDiagnosis> MedicalDiagnoses => Set<MedicalDiagnosis>();

    public DbSet<MedicalFile> MedicalFiles => Set<MedicalFile>();

    public DbSet<MedicalFileOpening> MedicalFileOpenings => Set<MedicalFileOpening>();

    public DbSet<GuardianUpload> GuardianUploads => Set<GuardianUpload>();

    public DbSet<ReportReminder> ReportReminders => Set<ReportReminder>();

    public DbSet<StudentFacts> StudentFacts => Set<StudentFacts>();

    public DbSet<CareTeamMember> CareTeamMembers => Set<CareTeamMember>();

    public DbSet<DiagnosisSection> Sections => Set<DiagnosisSection>();

    public DbSet<SectionSkillItem> SectionItems => Set<SectionSkillItem>();

    public DbSet<SectionChecklist> SectionChecklists => Set<SectionChecklist>();

    public DbSet<ToolResult> ToolResults => Set<ToolResult>();

    public DbSet<OutsideReport> OutsideReports => Set<OutsideReport>();

    public DbSet<OutsideReportOpening> OutsideReportOpenings => Set<OutsideReportOpening>();

    public DbSet<HiddenPart> HiddenParts => Set<HiddenPart>();

    public DbSet<ParentItemsRequest> ParentItemsRequests => Set<ParentItemsRequest>();

    public DbSet<ParentItem> ParentItems => Set<ParentItem>();

    /// <summary>The rule of <see cref="EducationalDiagnosis.IsOpen"/> for a query.</summary>
    public IQueryable<EducationalDiagnosis> OpenEducationalDiagnoses =>
        EducationalDiagnoses.Where(d => d.State == EducationalDiagnosisState.InProgress || d.State == EducationalDiagnosisState.Submitted);

    /// <summary>The approved diagnosis that counts for each student: the one approved last.</summary>
    public IQueryable<EducationalDiagnosis> LatestApprovedDiagnoses =>
        EducationalDiagnoses.Where(d => d.State == EducationalDiagnosisState.Approved && !EducationalDiagnoses.Any(
            later => later.StudentId == d.StudentId && later.State == EducationalDiagnosisState.Approved
                && (later.ApprovedAt > d.ApprovedAt || later.ApprovedAt == d.ApprovedAt && later.Id > d.Id)));

    /// <summary>The Current medical diagnoses whose report is still owed.</summary>
    public IQueryable<MedicalDiagnosis> MedicalDiagnosesMissingReport =>
        MedicalDiagnoses.Where(d => d.State == MedicalDiagnosisState.Current && !d.ReportNotRequired
            && !MedicalFiles.Any(f => f.MedicalDiagnosisId == d.Id && f.Kind == MedicalFileKind.Report));

    /// <summary>The sections that somebody was given to fill and that are not signed, while their diagnosis is open.</summary>
    public IQueryable<GivenSection> GivenSections =>
        Sections.Where(s => s.AssigneeId != null && s.State != SectionState.Signed)
            .Join(OpenEducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (s, d) => new GivenSection { Section = s, StudentId = d.StudentId });

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DiagnosisDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
