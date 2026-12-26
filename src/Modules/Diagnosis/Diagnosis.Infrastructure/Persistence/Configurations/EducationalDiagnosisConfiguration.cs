using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Referrals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

internal sealed class EducationalDiagnosisConfiguration : IEntityTypeConfiguration<EducationalDiagnosis>
{
    public void Configure(EntityTypeBuilder<EducationalDiagnosis> b)
    {
        b.ToTable("educational_diagnoses");
        b.HasKey(d => d.Id);
        b.Property(d => d.Id).ValueGeneratedNever();
        b.Property(d => d.Purpose).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.State).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.CancelReason).HasMaxLength(EducationalDiagnosis.CancelReasonMaxLength);
        b.Ignore(d => d.Category);
        b.Property(d => d.CategoryCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(d => d.CategoryNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(d => d.CategoryNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(d => d.Degree).HasMaxLength(20);
        b.Property(d => d.Recommendations).HasMaxLength(EducationalDiagnosis.RecommendationsMaxLength);
        b.Property(d => d.Outcome).HasMaxLength(20);

        // Not even its name in the audit log: only one outcome has a review date.
        b.Property(d => d.ReviewDate).IsNotAudited();
        b.Property(d => d.Version).IsRowVersion();
        b.HasIndex(d => d.CategoryId);
        b.HasOne<Referral>().WithOne().HasForeignKey<EducationalDiagnosis>(d => d.ReferralId).OnDelete(DeleteBehavior.Restrict);

        b.HasOne<EducationalDiagnosis>().WithMany().HasForeignKey(d => d.PreviousDiagnosisId).OnDelete(DeleteBehavior.Restrict);

        // One open diagnosis per student, also when two are started at the same time.
        b.HasIndex(d => d.StudentId).IsUnique().HasFilter("\"State\" IN ('InProgress', 'Submitted')").HasDatabaseName("IX_educational_diagnoses_one_open");

        // The diagnoses of a student, and the approved one that counts for them.
        b.HasIndex(d => new { d.StudentId, d.StartedAt });
        b.HasIndex(d => new { d.StudentId, d.ApprovedAt }).HasFilter("\"State\" = 'Approved'");

        // For the job that reminds of it.
        b.HasIndex(d => d.ReviewDate).HasFilter("\"ReviewDate\" IS NOT NULL");
    }
}

internal sealed class ReviewReminderConfiguration : IEntityTypeConfiguration<ReviewReminder>
{
    public void Configure(EntityTypeBuilder<ReviewReminder> b)
    {
        b.ToTable("review_reminders");
        b.HasKey(r => r.EducationalDiagnosisId);
        b.Property(r => r.EducationalDiagnosisId).ValueGeneratedNever();
        b.HasOne<EducationalDiagnosis>().WithOne().HasForeignKey<ReviewReminder>(r => r.EducationalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ConsentOnFileConfiguration : IEntityTypeConfiguration<ConsentOnFile>
{
    public void Configure(EntityTypeBuilder<ConsentOnFile> b)
    {
        b.ToTable("consents_on_file");
        b.HasKey(c => c.EducationalDiagnosisId);
        b.Property(c => c.EducationalDiagnosisId).ValueGeneratedNever();
        b.Property(c => c.FileName).HasMaxLength(ConsentOnFile.FileNameMaxLength);
        b.Property(c => c.ContentType).HasMaxLength(100);
        b.Property(c => c.StorageKey).HasMaxLength(300);
        b.Property(c => c.Version).IsRowVersion();
        b.HasOne<EducationalDiagnosis>().WithOne().HasForeignKey<ConsentOnFile>(c => c.EducationalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
    }
}