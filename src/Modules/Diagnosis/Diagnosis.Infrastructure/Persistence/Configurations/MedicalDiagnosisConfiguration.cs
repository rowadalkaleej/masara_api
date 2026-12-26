using BuildingBlocks.Definitions;
using Diagnosis.Domain.MedicalDiagnoses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

// The catalog entries live in another module: referenced by id, counted by DiagnosisUsageProvider.

internal sealed class MedicalDiagnosisConfiguration : IEntityTypeConfiguration<MedicalDiagnosis>
{
    public void Configure(EntityTypeBuilder<MedicalDiagnosis> b)
    {
        b.ToTable("medical_diagnoses");
        b.HasKey(d => d.Id);
        b.Property(d => d.Id).ValueGeneratedNever();
        b.Property(d => d.DiagnosisCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(d => d.DiagnosisNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(d => d.DiagnosisNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(d => d.CategoryCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(d => d.CategoryNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(d => d.CategoryNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(d => d.SubtypeCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(d => d.SubtypeNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(d => d.SubtypeNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(d => d.Severity).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.ReportCode).HasMaxLength(MedicalDiagnosis.ReportCodeMaxLength);
        b.Property(d => d.BodyType).HasConversion<string>().HasMaxLength(30);
        b.Property(d => d.BodyName).HasMaxLength(MedicalDiagnosis.NameMaxLength);
        b.Property(d => d.ProfessionalName).HasMaxLength(MedicalDiagnosis.NameMaxLength);
        b.Property(d => d.ReportNumber).HasMaxLength(MedicalDiagnosis.ReportNumberMaxLength);
        b.Property(d => d.Recommendations).HasMaxLength(MedicalDiagnosis.TextMaxLength);
        b.Property(d => d.Notes).HasMaxLength(MedicalDiagnosis.TextMaxLength);
        b.Property(d => d.State).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.Version).IsRowVersion();
        b.HasIndex(d => new { d.StudentId, d.EnteredAt });
        b.HasIndex(d => d.DiagnosisId);
        b.HasIndex(d => d.CategoryId);

        // For the job that reminds of it.
        b.HasIndex(d => d.ReportExpectedOn).HasFilter("\"ReportExpectedOn\" IS NOT NULL AND \"State\" = 'Current'");
    }
}

internal sealed class MedicalFileConfiguration : IEntityTypeConfiguration<MedicalFile>
{
    public void Configure(EntityTypeBuilder<MedicalFile> b)
    {
        b.ToTable("medical_files");
        b.HasKey(f => f.Id);
        b.Property(f => f.Id).ValueGeneratedNever();
        b.Property(f => f.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(f => f.FileName).HasMaxLength(MedicalFile.FileNameMaxLength);
        b.Property(f => f.ContentType).HasMaxLength(100);
        b.Property(f => f.StorageKey).HasMaxLength(300);
        b.HasOne<MedicalDiagnosis>().WithMany().HasForeignKey(f => f.MedicalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MedicalFileOpeningConfiguration : IEntityTypeConfiguration<MedicalFileOpening>
{
    public void Configure(EntityTypeBuilder<MedicalFileOpening> b)
    {
        b.ToTable("medical_file_openings", t => t.HasCheckConstraint(
            "CK_medical_file_openings_one_file", "num_nonnulls(\"MedicalFileId\", \"GuardianUploadId\") = 1"));
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.HasIndex(o => new { o.MedicalFileId, o.OpenedAt });
        b.HasIndex(o => new { o.GuardianUploadId, o.OpenedAt });
        b.HasOne<MedicalFile>().WithMany().HasForeignKey(o => o.MedicalFileId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GuardianUpload>().WithMany().HasForeignKey(o => o.GuardianUploadId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ReportReminderConfiguration : IEntityTypeConfiguration<ReportReminder>
{
    public void Configure(EntityTypeBuilder<ReportReminder> b)
    {
        b.ToTable("report_reminders");
        b.HasKey(r => new { r.MedicalDiagnosisId, r.ExpectedOn });
        b.HasOne<MedicalDiagnosis>().WithMany().HasForeignKey(r => r.MedicalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentFactsConfiguration : IEntityTypeConfiguration<StudentFacts>
{
    public void Configure(EntityTypeBuilder<StudentFacts> b)
    {
        b.ToTable("student_facts");
        b.HasKey(f => f.StudentId);
        b.Property(f => f.StudentId).ValueGeneratedNever();
        b.Property(f => f.NoorCategory).HasMaxLength(StudentFacts.NoorCategoryMaxLength);
        b.Property(f => f.DisabilityCardNumber).HasMaxLength(StudentFacts.CardNumberMaxLength);
        b.Property(f => f.Version).IsRowVersion();
    }
}
