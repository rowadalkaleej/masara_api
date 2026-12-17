using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using Education.Domain.Operations;
using Education.Domain.Structure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Education.Infrastructure.Persistence.Configurations;

/// <summary>Stages, grades, subjects and programs: one table each (TPC), the common columns from
/// <see cref="EducationDefinition"/>. Case-insensitive name uniqueness is a functional index written in the migration.</summary>
internal sealed class EducationDefinitionConfiguration : IEntityTypeConfiguration<EducationDefinition>
{
    public void Configure(EntityTypeBuilder<EducationDefinition> b)
    {
        b.UseTpcMappingStrategy();
        b.HasKey(d => d.Id);
        b.Property(d => d.Id).ValueGeneratedNever();
        b.Property(d => d.Code).HasMaxLength(EducationDefinition.CodeMaxLength).IsRequired();
        b.Property(d => d.NameAr).HasMaxLength(EducationDefinition.NameMaxLength).IsRequired();
        b.Property(d => d.NameEn).HasMaxLength(EducationDefinition.NameMaxLength).IsRequired();
        b.Property(d => d.DescriptionAr).HasMaxLength(EducationDefinition.DescriptionMaxLength);
        b.Property(d => d.DescriptionEn).HasMaxLength(EducationDefinition.DescriptionMaxLength);
        b.Property(d => d.Status).HasConversion<short>();
        b.Property(d => d.Version).IsRowVersion().IsNotAudited();
    }

    internal static void Common<T>(EntityTypeBuilder<T> b, string table, Action<TableBuilder<T>>? more = null)
        where T : EducationDefinition
    {
        b.ToTable(table, t =>
        {
            t.HasCheckConstraint($"ck_{table}_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
            t.HasCheckConstraint($"ck_{table}_status", "\"Status\" IN (0, 1)");
            more?.Invoke(t);
        });
        b.HasIndex(d => d.Code).IsUnique().HasDatabaseName($"ux_{table}_code");
    }
}

internal sealed class StageConfiguration : IEntityTypeConfiguration<Stage>
{
    public void Configure(EntityTypeBuilder<Stage> b)
    {
        EducationDefinitionConfiguration.Common(b, "stages", t => t.HasCheckConstraint("ck_stages_age",
            "(\"AgeMinMonths\" IS NULL OR \"AgeMinMonths\" BETWEEN 0 AND 360) AND (\"AgeMaxMonths\" IS NULL OR \"AgeMaxMonths\" BETWEEN 0 AND 360)"
            + " AND (\"AgeMinMonths\" IS NULL OR \"AgeMaxMonths\" IS NULL OR \"AgeMinMonths\" <= \"AgeMaxMonths\")"));
        b.HasIndex(s => s.Sequence).HasDatabaseName("ix_stages_sequence");
    }
}

internal sealed class GradeConfiguration : IEntityTypeConfiguration<Grade>
{
    public void Configure(EntityTypeBuilder<Grade> b)
    {
        EducationDefinitionConfiguration.Common(b, "grades");
        b.HasOne<Stage>().WithMany().HasForeignKey(g => g.StageId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(g => new { g.StageId, g.Sequence }).HasDatabaseName("ix_grades_stage_sequence");
        b.Property(g => g.ResultLayout).HasConversion<short?>();
    }
}

internal sealed class SubjectConfiguration : IEntityTypeConfiguration<Subject>
{
    public void Configure(EntityTypeBuilder<Subject> b) => EducationDefinitionConfiguration.Common(b, "subjects");
}

internal sealed class SpecializationConfiguration : IEntityTypeConfiguration<Specialization>
{
    public void Configure(EntityTypeBuilder<Specialization> b) => EducationDefinitionConfiguration.Common(b, "specializations");
}

internal sealed class ProgramConfiguration : IEntityTypeConfiguration<Program>
{
    public void Configure(EntityTypeBuilder<Program> b)
    {
        EducationDefinitionConfiguration.Common(b, "programs", t => t.HasCheckConstraint("ck_programs_duration",
            "(\"DurationValue\" IS NULL AND \"DurationUnit\" IS NULL) OR (\"DurationUnit\" IS NOT NULL AND \"DurationValue\" BETWEEN 1 AND 120 AND \"DurationUnit\" IN (0, 1, 2))"));
        b.Property(p => p.ObjectivesAr).HasMaxLength(Program.TextMaxLength);
        b.Property(p => p.ObjectivesEn).HasMaxLength(Program.TextMaxLength);
        b.Property(p => p.EligibilityAr).HasMaxLength(Program.TextMaxLength);
        b.Property(p => p.EligibilityEn).HasMaxLength(Program.TextMaxLength);
        b.Property(p => p.DurationUnit).HasConversion<short?>();
        b.Property(p => p.ResultLayout).HasConversion<short?>();
        b.Property(p => p.Links).HasColumnType("jsonb").IsRequired();
    }
}

internal sealed class ProgramStageConfiguration : IEntityTypeConfiguration<ProgramStage>
{
    public void Configure(EntityTypeBuilder<ProgramStage> b)
    {
        b.ToTable("program_stages");
        b.HasKey(l => new { l.ProgramId, l.StageId });
        b.HasOne<Program>().WithMany().HasForeignKey(l => l.ProgramId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Stage>().WithMany().HasForeignKey(l => l.StageId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(l => l.StageId);
    }
}

internal sealed class ProgramGradeConfiguration : IEntityTypeConfiguration<ProgramGrade>
{
    public void Configure(EntityTypeBuilder<ProgramGrade> b)
    {
        b.ToTable("program_grades");
        b.HasKey(l => new { l.ProgramId, l.GradeId });
        b.HasOne<Program>().WithMany().HasForeignKey(l => l.ProgramId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Grade>().WithMany().HasForeignKey(l => l.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(l => l.GradeId);
    }
}

internal sealed class ProgramSubjectConfiguration : IEntityTypeConfiguration<ProgramSubject>
{
    public void Configure(EntityTypeBuilder<ProgramSubject> b)
    {
        b.ToTable("program_subjects");
        b.HasKey(l => new { l.ProgramId, l.SubjectId });
        b.HasOne<Program>().WithMany().HasForeignKey(l => l.ProgramId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Subject>().WithMany().HasForeignKey(l => l.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(l => l.SubjectId);
    }
}

/// <summary>Diagnosis categories live in another schema: referenced by id, checked through the directory.</summary>
internal sealed class ProgramDiagnosisCategoryConfiguration : IEntityTypeConfiguration<ProgramDiagnosisCategory>
{
    public void Configure(EntityTypeBuilder<ProgramDiagnosisCategory> b)
    {
        b.ToTable("program_diagnosis_categories");
        b.HasKey(l => new { l.ProgramId, l.DiagnosisCategoryId });
        b.HasOne<Program>().WithMany().HasForeignKey(l => l.ProgramId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(l => l.DiagnosisCategoryId);
    }
}

internal sealed class ProgramSpecializationConfiguration : IEntityTypeConfiguration<ProgramSpecialization>
{
    public void Configure(EntityTypeBuilder<ProgramSpecialization> b)
    {
        b.ToTable("program_specializations");
        b.HasKey(l => new { l.ProgramId, l.SpecializationId });
        b.HasOne<Program>().WithMany().HasForeignKey(l => l.ProgramId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Specialization>().WithMany().HasForeignKey(l => l.SpecializationId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(l => l.SpecializationId);
    }
}

/// <summary>Diagnosis categories live in another schema: referenced by id, checked through the directory.</summary>
internal sealed class GroupDiagnosisCategoryConfiguration : IEntityTypeConfiguration<GroupDiagnosisCategory>
{
    public void Configure(EntityTypeBuilder<GroupDiagnosisCategory> b)
    {
        b.ToTable("group_diagnosis_categories");
        b.HasKey(l => new { l.GroupId, l.DiagnosisCategoryId });
        b.HasOne<Group>().WithMany().HasForeignKey(l => l.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(l => l.DiagnosisCategoryId);
    }
}

/// <summary>The starter seed's memory (D9): a code seeded once is never created again.</summary>
internal sealed class SeedMarkerConfiguration : IEntityTypeConfiguration<DefinitionSeedMarker>
{
    public void Configure(EntityTypeBuilder<DefinitionSeedMarker> b)
    {
        b.ToTable("seed_markers");
        b.HasKey(m => new { m.Type, m.Code });
        b.Property(m => m.Type).HasMaxLength(60);
        b.Property(m => m.Code).HasMaxLength(EducationDefinition.CodeMaxLength);
    }
}
