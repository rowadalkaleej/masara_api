using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.GuardianView;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

internal sealed class HiddenPartConfiguration : IEntityTypeConfiguration<HiddenPart>
{
    private const string IsHidden = "\"ShownAt\" IS NULL";

    public void Configure(EntityTypeBuilder<HiddenPart> b)
    {
        b.ToTable("hidden_parts", t => t.HasCheckConstraint(
            "CK_hidden_parts_one_part", "num_nonnulls(\"MedicalDiagnosisId\", \"MedicalFileId\", \"EducationalDiagnosisId\", \"SectionId\") = 1"));
        b.HasKey(h => h.Id);
        b.Property(h => h.Id).ValueGeneratedNever();
        b.HasOne<MedicalDiagnosis>().WithMany().HasForeignKey(h => h.MedicalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<MedicalFile>().WithMany().HasForeignKey(h => h.MedicalFileId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EducationalDiagnosis>().WithMany().HasForeignKey(h => h.EducationalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<DiagnosisSection>().WithMany().HasForeignKey(h => h.SectionId).OnDelete(DeleteBehavior.Restrict);

        // A part is hidden once at a time.
        b.HasIndex(h => h.MedicalDiagnosisId).IsUnique().HasFilter(IsHidden);
        b.HasIndex(h => h.MedicalFileId).IsUnique().HasFilter(IsHidden);
        b.HasIndex(h => h.EducationalDiagnosisId).IsUnique().HasFilter(IsHidden);
        b.HasIndex(h => h.SectionId).IsUnique().HasFilter(IsHidden);
    }
}

internal sealed class ParentItemsRequestConfiguration : IEntityTypeConfiguration<ParentItemsRequest>
{
    public void Configure(EntityTypeBuilder<ParentItemsRequest> b)
    {
        b.ToTable("parent_items_requests");
        b.HasKey(r => r.EducationalDiagnosisId);
        b.Property(r => r.EducationalDiagnosisId).ValueGeneratedNever();
        b.Property(r => r.Version).IsRowVersion();
        b.HasOne<EducationalDiagnosis>().WithOne().HasForeignKey<ParentItemsRequest>(r => r.EducationalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(r => r.Items).WithOne().HasForeignKey(i => i.EducationalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ParentItemConfiguration : IEntityTypeConfiguration<ParentItem>
{
    public void Configure(EntityTypeBuilder<ParentItem> b)
    {
        b.ToTable("parent_items");
        b.HasKey(i => i.SectionItemId);
        b.Property(i => i.SectionItemId).ValueGeneratedNever();
        b.Property(i => i.YesNo).HasConversion<string>().HasMaxLength(20);
        b.Property(i => i.Note).HasMaxLength(DiagnosisSection.NoteMaxLength);
        b.HasOne<SectionSkillItem>().WithOne().HasForeignKey<ParentItem>(i => i.SectionItemId).OnDelete(DeleteBehavior.Restrict);
    }
}
