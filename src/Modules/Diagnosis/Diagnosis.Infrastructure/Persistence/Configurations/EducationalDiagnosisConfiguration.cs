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
        b.Property(d => d.Version).IsRowVersion();
        b.HasOne<Referral>().WithOne().HasForeignKey<EducationalDiagnosis>(d => d.ReferralId).OnDelete(DeleteBehavior.Restrict);

        // One open diagnosis per student, also when two referrals are accepted at the same time.
        b.HasIndex(d => d.StudentId).IsUnique().HasFilter("\"State\" IN ('InProgress', 'Submitted')").HasDatabaseName("IX_educational_diagnoses_one_open");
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