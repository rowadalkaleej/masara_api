using Diagnosis.Domain.EducationalDiagnoses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

internal sealed class ReDiagnosisDueDateConfiguration : IEntityTypeConfiguration<ReDiagnosisDueDate>
{
    public void Configure(EntityTypeBuilder<ReDiagnosisDueDate> b)
    {
        b.ToTable("re_diagnosis_due_dates");
        b.HasKey(d => d.StudentId);
        b.Property(d => d.StudentId).ValueGeneratedNever();
        b.Property(d => d.Version).IsRowVersion();
        b.HasOne<EducationalDiagnosis>().WithMany().HasForeignKey(d => d.ClearedForDiagnosisId).OnDelete(DeleteBehavior.Restrict);

        // For the job that reminds of it.
        b.HasIndex(d => d.DueOn).HasFilter("\"DueOn\" IS NOT NULL");
    }
}

internal sealed class ReDiagnosisReminderConfiguration : IEntityTypeConfiguration<ReDiagnosisReminder>
{
    public void Configure(EntityTypeBuilder<ReDiagnosisReminder> b)
    {
        b.ToTable("re_diagnosis_reminders");
        b.HasKey(r => new { r.StudentId, r.DueOn });
        b.HasOne<ReDiagnosisDueDate>().WithMany().HasForeignKey(r => r.StudentId).OnDelete(DeleteBehavior.Restrict);
    }
}
