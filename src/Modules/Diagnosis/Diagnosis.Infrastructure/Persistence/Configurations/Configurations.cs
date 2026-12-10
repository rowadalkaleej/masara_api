using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Domain.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

// Tables of the diagnosis schema (database.md). Students, users, years, subjects, skills and scales live in other
// modules: referenced by id, checked in code.

internal sealed class DiagnosisCategoryConfiguration : IEntityTypeConfiguration<DiagnosisCategory>
{
    public void Configure(EntityTypeBuilder<DiagnosisCategory> b)
    {
        b.ToTable("diagnosis_categories");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.Property(e => e.DescriptionAr).HasMaxLength(2000);
        b.Property(e => e.DescriptionEn).HasMaxLength(2000);
        b.Property(e => e.Version).IsRowVersion();
        b.HasIndex(e => e.Code).IsUnique();
        b.HasOne<DiagnosisCategory>().WithMany().HasForeignKey(e => e.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DiagnosisDefinitionConfiguration : IEntityTypeConfiguration<DiagnosisDefinition>
{
    public void Configure(EntityTypeBuilder<DiagnosisDefinition> b)
    {
        b.ToTable("diagnoses");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.Property(e => e.DescriptionAr).HasMaxLength(2000);
        b.Property(e => e.DescriptionEn).HasMaxLength(2000);
        b.Property(e => e.Codes).HasJson<IReadOnlyList<DiagnosisCode>>([]);
        b.Property(e => e.Subtypes).HasJson<IReadOnlyList<DiagnosisSubtype>>([]);
        b.Property(e => e.Scales).HasJson<IReadOnlyList<SeverityScale>>([]);
        b.Property(e => e.Fields).HasJson<IReadOnlyList<ReportField>>([]);
        b.Property(e => e.Version).IsRowVersion();
        b.HasIndex(e => e.Code).IsUnique();
        b.HasOne<DiagnosisCategory>().WithMany().HasForeignKey(e => e.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NoorCategoryConfiguration : IEntityTypeConfiguration<NoorCategory>
{
    public void Configure(EntityTypeBuilder<NoorCategory> b)
    {
        b.ToTable("noor_categories");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.HasIndex(e => e.Code).IsUnique();
    }
}

internal sealed class AssessmentInstrumentConfiguration : IEntityTypeConfiguration<AssessmentInstrument>
{
    public void Configure(EntityTypeBuilder<AssessmentInstrument> b)
    {
        b.ToTable("assessment_instruments");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(300);
        b.Property(e => e.NameEn).HasMaxLength(300);
        b.HasIndex(e => e.Code).IsUnique();
    }
}

internal sealed class DiagnosisMetricConfiguration : IEntityTypeConfiguration<DiagnosisMetric>
{
    public void Configure(EntityTypeBuilder<DiagnosisMetric> b)
    {
        b.ToTable("diagnosis_metrics");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Discipline).HasConversion<string>().HasMaxLength(30);
        b.Property(e => e.Respondent).HasConversion<string>().HasMaxLength(10);
        b.Property(e => e.Threshold).HasPrecision(12, 3);
        // Core metrics have no diagnosis: NULLS NOT DISTINCT keeps one row per skill there too.
        b.HasIndex(e => new { e.DiagnosisId, e.SkillId }).IsUnique().AreNullsDistinct(false);
        b.HasIndex(e => e.SkillId);
        b.HasOne<DiagnosisDefinition>().WithMany().HasForeignKey(e => e.DiagnosisId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CareTeamMemberConfiguration : IEntityTypeConfiguration<CareTeamMember>
{
    public void Configure(EntityTypeBuilder<CareTeamMember> b)
    {
        b.ToTable("care_team_members");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Discipline).HasConversion<string>().HasMaxLength(30);
        b.Property(e => e.Role).HasMaxLength(CareTeamMember.RoleMaxLength);
        b.HasIndex(e => new { e.StudentId, e.AcademicYearId, e.UserId, e.Discipline, e.SubjectId }).IsUnique().AreNullsDistinct(false);
        b.HasIndex(e => new { e.UserId, e.AcademicYearId });
    }
}

internal sealed class StudentDiagnosisConfiguration : IEntityTypeConfiguration<StudentDiagnosis>
{
    public void Configure(EntityTypeBuilder<StudentDiagnosis> b)
    {
        b.ToTable("student_diagnoses");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.ClassificationSystem).HasMaxLength(20);
        b.Property(e => e.ClassificationCode).HasMaxLength(30);
        b.Property(e => e.SourceType).HasMaxLength(40);
        b.Property(e => e.SourceName).HasMaxLength(200);
        b.Property(e => e.SourceCity).HasMaxLength(100);
        b.Property(e => e.ProfessionalName).HasMaxLength(200);
        b.Property(e => e.ProfessionalSpecialization).HasMaxLength(200);
        b.Property(e => e.ProfessionalLicence).HasMaxLength(50);
        b.Property(e => e.ReportNumber).HasMaxLength(50);
        b.Property(e => e.ReportLanguage).HasMaxLength(20);
        b.Property(e => e.Recommendations).HasMaxLength(4000);
        b.Property(e => e.Notes).HasMaxLength(4000);
        b.Property(e => e.SubtypeIds).HasJson<IReadOnlyList<Guid>>([]);
        b.Property(e => e.Severities).HasJson<IReadOnlyList<SeverityValue>>([]);
        b.Property(e => e.Values).HasJson<IReadOnlyList<FieldValue>>([]);
        b.Property(e => e.Tests).HasJson<IReadOnlyList<TestResult>>([]);
        b.Property(e => e.PartOfIds).HasJson<IReadOnlyList<Guid>>([]);
        b.Property(e => e.Version).IsRowVersion();
        b.HasOne<DiagnosisDefinition>().WithMany().HasForeignKey(e => e.DiagnosisId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.History).WithOne().HasForeignKey(h => h.StudentDiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Attachments).WithOne().HasForeignKey(a => a.StudentDiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(e => e.History).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Navigation(e => e.Attachments).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasIndex(e => e.StudentId);
        b.HasIndex(e => new { e.DiagnosisId, e.Status });
        // DX8: at most one primary diagnosis per student (also kept by the handler).
        b.HasIndex(e => e.StudentId).IsUnique().HasFilter("\"IsPrimary\"").HasDatabaseName("IX_student_diagnoses_one_primary");
    }
}

internal sealed class DiagnosisStatusChangeConfiguration : IEntityTypeConfiguration<DiagnosisStatusChange>
{
    public void Configure(EntityTypeBuilder<DiagnosisStatusChange> b)
    {
        b.ToTable("student_diagnosis_history");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.From).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.To).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Reason).HasMaxLength(DiagnosisStatusChange.ReasonMaxLength);
    }
}

internal sealed class DiagnosisAttachmentConfiguration : IEntityTypeConfiguration<DiagnosisAttachment>
{
    public void Configure(EntityTypeBuilder<DiagnosisAttachment> b)
    {
        b.ToTable("student_diagnosis_attachments");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Kind).HasMaxLength(20);
        b.Property(e => e.FileName).HasMaxLength(255);
        b.Property(e => e.ContentType).HasMaxLength(100);
        b.Property(e => e.StorageKey).HasMaxLength(300);
        b.HasIndex(e => e.StudentId);
    }
}

internal sealed class DisabilityProfileConfiguration : IEntityTypeConfiguration<DisabilityProfile>
{
    public void Configure(EntityTypeBuilder<DisabilityProfile> b)
    {
        b.ToTable("disability_profiles");
        b.HasKey(e => e.StudentId);
        b.Property(e => e.StudentId).ValueGeneratedNever();
        b.Property(e => e.DisabilityCardNumber).HasMaxLength(50);
        b.Property(e => e.FamilyHistoryRelation).HasMaxLength(200);
        b.Property(e => e.ChronicConditions).HasMaxLength(2000);
        b.Property(e => e.Version).IsRowVersion();
        b.HasOne<NoorCategory>().WithMany().HasForeignKey(e => e.NoorCategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EvaluationConfiguration : IEntityTypeConfiguration<Evaluation>
{
    public void Configure(EntityTypeBuilder<Evaluation> b)
    {
        b.ToTable("evaluations");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.ParentVisibility).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Reason).HasMaxLength(1000);
        b.Property(e => e.Summary).HasMaxLength(Evaluation.TextMaxLength);
        b.Property(e => e.Version).IsRowVersion();
        b.HasMany(e => e.Sections).WithOne().HasForeignKey(s => s.EvaluationId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Items).WithOne().HasForeignKey(i => i.EvaluationId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(e => e.Sections).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Navigation(e => e.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasIndex(e => new { e.StudentId, e.Status });
        // One open (in progress or submitted) evaluation per student.
        b.HasIndex(e => e.StudentId).IsUnique().HasFilter("\"Status\" IN ('InProgress', 'Submitted')").HasDatabaseName("IX_evaluations_one_open");
    }
}

internal sealed class EvaluationSectionConfiguration : IEntityTypeConfiguration<EvaluationSection>
{
    public void Configure(EntityTypeBuilder<EvaluationSection> b)
    {
        b.ToTable("evaluation_sections");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Discipline).HasConversion<string>().HasMaxLength(30);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Strengths).HasMaxLength(Evaluation.TextMaxLength);
        b.Property(e => e.Weaknesses).HasMaxLength(Evaluation.TextMaxLength);
        b.Property(e => e.ReturnReason).HasMaxLength(1000);
        b.HasIndex(e => new { e.AssigneeId, e.Status });
    }
}

internal sealed class EvaluationItemConfiguration : IEntityTypeConfiguration<EvaluationItem>
{
    public void Configure(EntityTypeBuilder<EvaluationItem> b)
    {
        b.ToTable("evaluation_items");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.SkillCode).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(300);
        b.Property(e => e.NameEn).HasMaxLength(300);
        b.Property(e => e.ObservableBehaviorAr).HasMaxLength(2000);
        b.Property(e => e.ObservableBehaviorEn).HasMaxLength(2000);
        b.Property(e => e.HeadingNameAr).HasMaxLength(200);
        b.Property(e => e.HeadingNameEn).HasMaxLength(200);
        b.Property(e => e.ScaleCode).HasMaxLength(30);
        b.Property(e => e.Levels).HasJson<IReadOnlyList<ScaleLevelSnapshot>>([]);
        b.Property(e => e.SourceDiagnosisIds).HasJson<IReadOnlyList<Guid>>([]);
        b.Property(e => e.Threshold).HasPrecision(12, 3);
        b.Property(e => e.Respondent).HasConversion<string>().HasMaxLength(10);
        b.Property(e => e.RemovedReason).HasMaxLength(1000);
        b.Property(e => e.Staff).HasNullableJson();
        b.Property(e => e.Parent).HasNullableJson();
        b.Property(e => e.Decision).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.DecisionNote).HasMaxLength(EvaluationItem.NoteMaxLength);
        b.HasOne<EvaluationSection>().WithMany().HasForeignKey(e => e.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => e.SkillId);
    }
}

internal sealed class SeedMarkerConfiguration : IEntityTypeConfiguration<SeedMarker>
{
    public void Configure(EntityTypeBuilder<SeedMarker> b)
    {
        b.ToTable("seed_markers");
        b.HasKey(e => e.Key);
        b.Property(e => e.Key).HasMaxLength(100);
    }
}
