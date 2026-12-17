using Diagnosis.Domain.Definitions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

// Tables of the diagnosis schema (Diagnosis v2 step 1, database.md §1).

internal sealed class DiagnosisCategoryConfiguration : IEntityTypeConfiguration<DiagnosisCategory>
{
    public void Configure(EntityTypeBuilder<DiagnosisCategory> b)
    {
        b.ToTable("diagnosis_categories", t => t.HasCheckConstraint("CK_diagnosis_categories_level", "\"Level\" BETWEEN 1 AND 3"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Level).HasColumnType("smallint");
        b.Property(e => e.Code).HasMaxLength(DiagnosisCategory.CodeMaxLength);
        b.Property(e => e.NameAr).HasMaxLength(DiagnosisCategory.NameMaxLength);
        b.Property(e => e.NameEn).HasMaxLength(DiagnosisCategory.NameMaxLength);
        b.Property(e => e.DescriptionAr).HasMaxLength(DiagnosisCategory.DescriptionMaxLength);
        b.Property(e => e.DescriptionEn).HasMaxLength(DiagnosisCategory.DescriptionMaxLength);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        b.Property(e => e.Version).IsRowVersion();
        b.HasIndex(e => e.Code).IsUnique();
        b.HasIndex(e => new { e.ParentId, e.Sequence });
        // No two siblings (top categories included) with the same name.
        b.HasIndex(e => new { e.ParentId, e.NameAr }).IsUnique().AreNullsDistinct(false);
        b.HasIndex(e => new { e.ParentId, e.NameEn }).IsUnique().AreNullsDistinct(false);
        b.HasOne<DiagnosisCategory>().WithMany().HasForeignKey(e => e.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DiagnosisDefinitionConfiguration : IEntityTypeConfiguration<DiagnosisDefinition>
{
    public void Configure(EntityTypeBuilder<DiagnosisDefinition> b)
    {
        b.ToTable("diagnoses", t =>
        {
            t.HasCheckConstraint("CK_diagnoses_status", "\"Status\" IN ('Draft', 'Active', 'Inactive')");
            t.HasCheckConstraint("CK_diagnoses_nature", "\"Nature\" IN ('Clinical', 'SchoolConcern')");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(DiagnosisDefinition.CodeMaxLength);
        b.Property(e => e.NameAr).HasMaxLength(DiagnosisDefinition.NameMaxLength);
        b.Property(e => e.NameEn).HasMaxLength(DiagnosisDefinition.NameMaxLength);
        b.Property(e => e.ShortNameAr).HasMaxLength(DiagnosisDefinition.ShortNameMaxLength);
        b.Property(e => e.ShortNameEn).HasMaxLength(DiagnosisDefinition.ShortNameMaxLength);
        b.Property(e => e.Abbreviation).HasMaxLength(DiagnosisDefinition.AbbreviationMaxLength);
        b.Property(e => e.Nature).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.DescriptionAr).HasMaxLength(DiagnosisDefinition.DescriptionMaxLength);
        b.Property(e => e.DescriptionEn).HasMaxLength(DiagnosisDefinition.DescriptionMaxLength);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(DiagnosisStatus.Draft).HasSentinel((DiagnosisStatus)(-1));
        b.Property(e => e.Version).IsRowVersion();
        b.HasIndex(e => e.Code).IsUnique();
        b.HasIndex(e => e.NameAr).IsUnique();
        b.HasIndex(e => e.NameEn).IsUnique();
        b.HasIndex(e => new { e.CategoryId, e.Sequence });
        b.HasIndex(e => e.Status);
        b.HasOne<DiagnosisCategory>().WithMany().HasForeignKey(e => e.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.Classifications).WithOne().HasForeignKey(c => c.DiagnosisId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(e => e.Classifications).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

internal sealed class DiagnosisClassificationConfiguration : IEntityTypeConfiguration<DiagnosisClassification>
{
    public void Configure(EntityTypeBuilder<DiagnosisClassification> b)
    {
        b.ToTable("diagnosis_classifications", t =>
        {
            t.HasCheckConstraint("CK_diagnosis_classifications_system", "\"System\" IN ('ICD10', 'ICD11', 'DSM5TR', 'Other')");
            t.HasCheckConstraint("CK_diagnosis_classifications_system_other", "\"System\" <> 'Other' OR \"SystemOther\" IS NOT NULL");
            t.HasCheckConstraint("CK_diagnosis_classifications_url", "\"ReferenceUrl\" IS NULL OR \"ReferenceUrl\" LIKE 'https://%'");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(20);
        b.Property(e => e.System).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.SystemOther).HasMaxLength(DiagnosisClassification.SystemOtherMaxLength);
        b.Property(e => e.StandardCode).HasMaxLength(DiagnosisClassification.StandardCodeMaxLength);
        b.Property(e => e.Version).HasMaxLength(DiagnosisClassification.VersionMaxLength);
        b.Property(e => e.OfficialName).HasMaxLength(DiagnosisClassification.OfficialNameMaxLength);
        b.Property(e => e.ReferenceUrl).HasMaxLength(DiagnosisClassification.ReferenceUrlMaxLength);
        b.Property(e => e.Notes).HasMaxLength(DiagnosisClassification.NotesMaxLength);
        b.HasIndex(e => e.Code).IsUnique();
        b.HasIndex(e => new { e.DiagnosisId, e.System, e.StandardCode }).IsUnique();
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
