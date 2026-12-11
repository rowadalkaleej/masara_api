using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Domain.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

// Tables of the diagnosis schema (database.md, revision 2: no jsonb, every list is a child table with a foreign key).
// Students, users, years, subjects and skills live in other modules: referenced by id, checked in code.

internal sealed class DisciplineConfiguration : IEntityTypeConfiguration<Discipline>
{
    public void Configure(EntityTypeBuilder<Discipline> b)
    {
        b.ToTable("disciplines");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(40);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.Property(e => e.Version).IsRowVersion();
        b.HasIndex(e => e.Code).IsUnique();
    }
}

internal sealed class EvaluationTypeConfiguration : IEntityTypeConfiguration<EvaluationType>
{
    public void Configure(EntityTypeBuilder<EvaluationType> b)
    {
        b.ToTable("evaluation_types");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(40);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.Property(e => e.Purpose).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Version).IsRowVersion();
        b.HasIndex(e => e.Code).IsUnique();
        // At most one active type for the Initial and the Review purpose (the rules pick it).
        b.HasIndex(e => e.Purpose).IsUnique().HasFilter("\"IsActive\" AND \"Purpose\" IN ('Initial', 'Review')")
            .HasDatabaseName("IX_evaluation_types_one_active_purpose");
    }
}

internal sealed class RatingLevelConfiguration : IEntityTypeConfiguration<RatingLevel>
{
    public void Configure(EntityTypeBuilder<RatingLevel> b)
    {
        b.ToTable("rating_levels", t => t.HasCheckConstraint("CK_rating_levels_value", "\"Value\" BETWEEN 0 AND 10"));
        b.HasKey(e => e.Value);
        b.Property(e => e.Value).ValueGeneratedNever();
        b.Property(e => e.MeaningAr).HasMaxLength(200);
        b.Property(e => e.MeaningEn).HasMaxLength(200);
    }
}

internal sealed class RatingSettingsConfiguration : IEntityTypeConfiguration<RatingSettings>
{
    public void Configure(EntityTypeBuilder<RatingSettings> b)
    {
        b.ToTable("rating_settings", t => t.HasCheckConstraint("CK_rating_settings_weak_below", "\"WeakBelow\" BETWEEN 1 AND 10"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
    }
}

internal sealed class DomainDisciplineConfiguration : IEntityTypeConfiguration<DomainDiscipline>
{
    public void Configure(EntityTypeBuilder<DomainDiscipline> b)
    {
        b.ToTable("domain_disciplines");
        b.HasKey(e => e.DomainId);
        b.Property(e => e.DomainId).ValueGeneratedNever();
        b.HasOne<Discipline>().WithMany().HasForeignKey(e => e.DisciplineId).OnDelete(DeleteBehavior.Restrict);
    }
}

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
        b.Property(e => e.Version).IsRowVersion();
        b.HasIndex(e => e.Code).IsUnique();
        b.HasOne<DiagnosisCategory>().WithMany().HasForeignKey(e => e.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.Codes).WithOne().HasForeignKey(c => c.DiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Subtypes).WithOne().HasForeignKey(c => c.DiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Scales).WithOne().HasForeignKey(c => c.DiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Fields).WithOne().HasForeignKey(c => c.DiagnosisId).OnDelete(DeleteBehavior.Cascade);
        foreach (string navigation in new[] { nameof(DiagnosisDefinition.Codes), nameof(DiagnosisDefinition.Subtypes), nameof(DiagnosisDefinition.Scales),
                     nameof(DiagnosisDefinition.Fields) })
        {
            b.Navigation(navigation).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        }
    }
}

internal sealed class DiagnosisCodeConfiguration : IEntityTypeConfiguration<DiagnosisCode>
{
    public void Configure(EntityTypeBuilder<DiagnosisCode> b)
    {
        b.ToTable("diagnosis_codes");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.System).HasMaxLength(20);
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.SystemOther).HasMaxLength(100);
        b.Property(e => e.LabelAr).HasMaxLength(300);
        b.Property(e => e.LabelEn).HasMaxLength(300);
        b.HasIndex(e => new { e.DiagnosisId, e.System, e.Code }).IsUnique();
    }
}

internal sealed class DiagnosisSubtypeConfiguration : IEntityTypeConfiguration<DiagnosisSubtype>
{
    public void Configure(EntityTypeBuilder<DiagnosisSubtype> b)
    {
        b.ToTable("diagnosis_subtypes");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.Property(e => e.Group).HasMaxLength(40);
        b.HasIndex(e => new { e.DiagnosisId, e.Code }).IsUnique();
    }
}

internal sealed class SeverityScaleConfiguration : IEntityTypeConfiguration<SeverityScale>
{
    public void Configure(EntityTypeBuilder<SeverityScale> b)
    {
        b.ToTable("diagnosis_severity_scales", t => t.HasCheckConstraint("CK_diagnosis_severity_scales_range", "\"MinValue\" <= \"MaxValue\""));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.Property(e => e.PerSide).HasMaxLength(10);
        b.HasIndex(e => new { e.DiagnosisId, e.Code }).IsUnique();
        b.HasMany(e => e.Levels).WithOne().HasForeignKey(l => l.ScaleId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(e => e.Levels).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

internal sealed class SeverityLevelConfiguration : IEntityTypeConfiguration<SeverityLevel>
{
    public void Configure(EntityTypeBuilder<SeverityLevel> b)
    {
        b.ToTable("diagnosis_severity_levels", t => t.HasCheckConstraint("CK_diagnosis_severity_levels_band", "\"From\" <= \"To\""));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.HasIndex(e => new { e.ScaleId, e.Code }).IsUnique();
    }
}

internal sealed class ReportFieldConfiguration : IEntityTypeConfiguration<ReportField>
{
    public void Configure(EntityTypeBuilder<ReportField> b)
    {
        b.ToTable("diagnosis_report_fields");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Unit).HasMaxLength(30);
        b.Property(e => e.Min).HasPrecision(12, 3);
        b.Property(e => e.Max).HasPrecision(12, 3);
        b.Property(e => e.PerSide).HasMaxLength(10);
        b.HasIndex(e => new { e.DiagnosisId, e.Code }).IsUnique();
        b.HasMany(e => e.Options).WithOne().HasForeignKey(o => o.FieldId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(e => e.Options).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

internal sealed class ReportFieldOptionConfiguration : IEntityTypeConfiguration<ReportFieldOption>
{
    public void Configure(EntityTypeBuilder<ReportFieldOption> b)
    {
        b.ToTable("diagnosis_report_field_options");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(30);
        b.Property(e => e.NameAr).HasMaxLength(200);
        b.Property(e => e.NameEn).HasMaxLength(200);
        b.HasIndex(e => new { e.FieldId, e.Code }).IsUnique();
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
        b.Property(e => e.Unit).HasMaxLength(DiagnosisMetric.UnitMaxLength);
        b.Property(e => e.Respondent).HasConversion<string>().HasMaxLength(10);
        b.Property(e => e.Threshold).HasPrecision(12, 3);
        b.HasOne<Discipline>().WithMany().HasForeignKey(e => e.DisciplineId).OnDelete(DeleteBehavior.Restrict);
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
        b.Property(e => e.Role).HasMaxLength(CareTeamMember.RoleMaxLength);
        b.HasOne<Discipline>().WithMany().HasForeignKey(e => e.DisciplineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.StudentId, e.AcademicYearId, e.UserId, e.DisciplineId, e.SubjectId }).IsUnique().AreNullsDistinct(false);
        b.HasIndex(e => new { e.UserId, e.AcademicYearId });
    }
}

internal sealed class StudentDiagnosisConfiguration : IEntityTypeConfiguration<StudentDiagnosis>
{
    public void Configure(EntityTypeBuilder<StudentDiagnosis> b)
    {
        b.ToTable("student_diagnoses");
        b.HasKey(e => e.Id);
        b.HasIndex(e => new { e.CurrentBranchId, e.Status });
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
        b.Property(e => e.Version).IsRowVersion();
        b.HasMany(e => e.SubtypeRows).WithOne().HasForeignKey(c => c.StudentDiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.SeverityRows).WithOne().HasForeignKey(c => c.StudentDiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.ValueRows).WithOne().HasForeignKey(c => c.StudentDiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.TestRows).WithOne().HasForeignKey(c => c.StudentDiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.PartRows).WithOne().HasForeignKey(c => c.CompositeId).OnDelete(DeleteBehavior.Cascade);
        b.Ignore(e => e.SubtypeIds);
        b.Ignore(e => e.Severities);
        b.Ignore(e => e.Values);
        b.Ignore(e => e.Tests);
        b.Ignore(e => e.PartOfIds);
        b.HasOne<StudentDiagnosis>().WithMany().HasForeignKey(e => e.CausedById).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<StudentDiagnosis>().WithMany().HasForeignKey(e => e.ReplacesId).OnDelete(DeleteBehavior.SetNull);
        foreach ((string navigation, string field) in new[]
                 {
                     (nameof(StudentDiagnosis.SubtypeRows), "_subtypes"), (nameof(StudentDiagnosis.SeverityRows), "_severities"),
                     (nameof(StudentDiagnosis.ValueRows), "_values"), (nameof(StudentDiagnosis.TestRows), "_tests"), (nameof(StudentDiagnosis.PartRows), "_parts"),
                 })
        {
            b.Navigation(navigation).HasField(field).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        }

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

internal sealed class StudentSubtypeConfiguration : IEntityTypeConfiguration<StudentSubtype>
{
    public void Configure(EntityTypeBuilder<StudentSubtype> b)
    {
        b.ToTable("student_diagnosis_subtypes");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.HasIndex(e => new { e.StudentDiagnosisId, e.SubtypeId }).IsUnique();
        b.HasOne<DiagnosisSubtype>().WithMany().HasForeignKey(e => e.SubtypeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentSeverityConfiguration : IEntityTypeConfiguration<StudentSeverity>
{
    public void Configure(EntityTypeBuilder<StudentSeverity> b)
    {
        b.ToTable("student_diagnosis_severities");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Side).HasMaxLength(10);
        b.HasIndex(e => new { e.StudentDiagnosisId, e.ScaleId, e.Side }).IsUnique().AreNullsDistinct(false);
        b.HasOne<SeverityScale>().WithMany().HasForeignKey(e => e.ScaleId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentFieldValueConfiguration : IEntityTypeConfiguration<StudentFieldValue>
{
    public void Configure(EntityTypeBuilder<StudentFieldValue> b)
    {
        b.ToTable("student_diagnosis_field_values");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Side).HasMaxLength(10);
        b.Property(e => e.Number).HasPrecision(12, 3);
        b.Property(e => e.Text).HasMaxLength(2000);
        b.HasIndex(e => new { e.StudentDiagnosisId, e.FieldId, e.Side }).IsUnique().AreNullsDistinct(false);
        b.HasOne<ReportField>().WithMany().HasForeignKey(e => e.FieldId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.Options).WithOne().HasForeignKey(o => o.FieldValueId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(e => e.Options).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

internal sealed class StudentFieldOptionConfiguration : IEntityTypeConfiguration<StudentFieldOption>
{
    public void Configure(EntityTypeBuilder<StudentFieldOption> b)
    {
        b.ToTable("student_diagnosis_field_value_options");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.HasIndex(e => new { e.FieldValueId, e.OptionId }).IsUnique();
        b.HasOne<ReportFieldOption>().WithMany().HasForeignKey(e => e.OptionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentTestConfiguration : IEntityTypeConfiguration<StudentTest>
{
    public void Configure(EntityTypeBuilder<StudentTest> b)
    {
        b.ToTable("student_diagnosis_tests");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Instrument).HasMaxLength(300);
        b.Property(e => e.Assessor).HasMaxLength(200);
        b.Property(e => e.Result).HasMaxLength(1000);
        b.HasIndex(e => e.StudentDiagnosisId);
        b.HasOne<AssessmentInstrument>().WithMany().HasForeignKey(e => e.InstrumentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentDiagnosisPartConfiguration : IEntityTypeConfiguration<StudentDiagnosisPart>
{
    public void Configure(EntityTypeBuilder<StudentDiagnosisPart> b)
    {
        b.ToTable("student_diagnosis_parts");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.HasIndex(e => new { e.CompositeId, e.PartId }).IsUnique();
        b.HasOne<StudentDiagnosis>().WithMany().HasForeignKey(e => e.PartId).OnDelete(DeleteBehavior.Restrict);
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
        b.Property(e => e.Purpose).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.HasOne<EvaluationType>().WithMany().HasForeignKey(e => e.TypeId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("CK_evaluations_weak_below", "\"WeakBelow\" BETWEEN 1 AND 10"));
        b.HasMany(e => e.Rating).WithOne().HasForeignKey(r => r.EvaluationId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(e => e.Rating).HasField("_rating").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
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
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.HasOne<Discipline>().WithMany().HasForeignKey(e => e.DisciplineId).OnDelete(DeleteBehavior.Restrict);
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
        b.Property(e => e.Unit).HasMaxLength(DiagnosisMetric.UnitMaxLength);
        b.Property(e => e.Threshold).HasPrecision(12, 3);
        b.Property(e => e.Respondent).HasConversion<string>().HasMaxLength(10);
        b.Property(e => e.RemovedReason).HasMaxLength(1000);
        b.Ignore(e => e.SourceDiagnosisIds);
        b.Ignore(e => e.Staff);
        b.Ignore(e => e.Parent);
        b.HasMany(e => e.Sources).WithOne().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Answers).WithOne().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(e => e.Sources).HasField("_sources").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        b.Navigation(e => e.Answers).HasField("_answers").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        b.Property(e => e.Decision).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.DecisionNote).HasMaxLength(EvaluationItem.NoteMaxLength);
        b.HasOne<EvaluationSection>().WithMany().HasForeignKey(e => e.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => e.SkillId);
    }
}

internal sealed class EvaluationRatingLevelConfiguration : IEntityTypeConfiguration<EvaluationRatingLevel>
{
    public void Configure(EntityTypeBuilder<EvaluationRatingLevel> b)
    {
        b.ToTable("evaluation_rating_levels");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.MeaningAr).HasMaxLength(200);
        b.Property(e => e.MeaningEn).HasMaxLength(200);
        b.HasIndex(e => new { e.EvaluationId, e.Value }).IsUnique();
    }
}

internal sealed class EvaluationItemSourceConfiguration : IEntityTypeConfiguration<EvaluationItemSource>
{
    public void Configure(EntityTypeBuilder<EvaluationItemSource> b)
    {
        b.ToTable("evaluation_item_sources");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.HasIndex(e => new { e.ItemId, e.DiagnosisId }).IsUnique();
        b.HasIndex(e => e.DiagnosisId);
        b.HasOne<DiagnosisDefinition>().WithMany().HasForeignKey(e => e.DiagnosisId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EvaluationAnswerConfiguration : IEntityTypeConfiguration<EvaluationAnswer>
{
    public void Configure(EntityTypeBuilder<EvaluationAnswer> b)
    {
        b.ToTable("evaluation_item_answers", t => t.HasCheckConstraint("CK_evaluation_item_answers_score", "\"Score\" IS NULL OR \"Score\" BETWEEN 0 AND 10"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Respondent).HasConversion<string>().HasMaxLength(10);
        b.Property(e => e.State).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Number).HasPrecision(12, 3);
        b.Property(e => e.Note).HasMaxLength(EvaluationItem.NoteMaxLength);
        b.HasIndex(e => new { e.ItemId, e.Respondent }).IsUnique();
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
