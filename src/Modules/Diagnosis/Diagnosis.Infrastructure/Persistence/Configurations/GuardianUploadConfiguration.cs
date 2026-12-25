using Diagnosis.Domain.MedicalDiagnoses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

internal sealed class GuardianUploadConfiguration : IEntityTypeConfiguration<GuardianUpload>
{
    public void Configure(EntityTypeBuilder<GuardianUpload> b)
    {
        b.ToTable("guardian_uploads");
        b.HasKey(u => u.Id);
        b.Property(u => u.Id).ValueGeneratedNever();
        b.Property(u => u.FileName).HasMaxLength(MedicalFile.FileNameMaxLength);
        b.Property(u => u.ContentType).HasMaxLength(100);
        b.Property(u => u.StorageKey).HasMaxLength(300);
        b.Property(u => u.Version).IsRowVersion();
        b.HasIndex(u => new { u.StudentId, u.UploadedAt });
        b.HasOne<MedicalFile>().WithOne().HasForeignKey<GuardianUpload>(u => u.MedicalFileId).OnDelete(DeleteBehavior.Restrict);
    }
}
