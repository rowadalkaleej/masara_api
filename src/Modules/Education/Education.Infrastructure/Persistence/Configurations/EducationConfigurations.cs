using System.Text.Json;
using BuildingBlocks.Auditing;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Domain.Structure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Education.Infrastructure.Persistence.Configurations;

internal sealed class AcademicYearConfiguration : IEntityTypeConfiguration<AcademicYear>
{
    public void Configure(EntityTypeBuilder<AcademicYear> b)
    {
        b.ToTable("academic_years", t => t.HasCheckConstraint("ck_academic_years_dates", "\"EndDate\" > \"StartDate\""));
        b.HasKey(y => y.Id);
        b.Property(y => y.Id).ValueGeneratedNever();
        b.Property(y => y.NameAr).HasMaxLength(AcademicYear.NameMaxLength).IsRequired();
        b.Property(y => y.NameEn).HasMaxLength(AcademicYear.NameMaxLength).IsRequired();
        b.Property(y => y.DescriptionAr).HasMaxLength(2000);
        b.Property(y => y.DescriptionEn).HasMaxLength(2000);
        b.Property(y => y.Status).HasConversion<short>();
        b.Property(y => y.Version).IsRowVersion().IsNotAudited();
        b.HasIndex(y => y.StartDate);
        b.HasIndex(y => y.Status).IsUnique().HasFilter("\"Status\" = 1").HasDatabaseName("ux_academic_years_active");
    }
}

internal sealed class AcademicTermConfiguration : IEntityTypeConfiguration<AcademicTerm>
{
    public void Configure(EntityTypeBuilder<AcademicTerm> b)
    {
        b.ToTable("academic_terms", t => t.HasCheckConstraint("ck_academic_terms_dates", "\"EndDate\" >= \"StartDate\""));
        b.HasKey(t => t.Id);
        b.Property(t => t.Id).ValueGeneratedNever();
        b.Property(t => t.NameAr).HasMaxLength(AcademicYear.NameMaxLength).IsRequired();
        b.Property(t => t.NameEn).HasMaxLength(AcademicYear.NameMaxLength).IsRequired();
        b.Property(t => t.Kind).HasConversion<short>();
        b.Property(t => t.Status).HasConversion<short>();
        b.Property(t => t.Version).IsRowVersion().IsNotAudited();
        b.HasOne<AcademicYear>().WithMany().HasForeignKey(t => t.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(t => new { t.AcademicYearId, t.Sequence }).IsUnique().HasDatabaseName("ux_academic_terms_sequence");
    }
}

internal sealed class BranchCalendarSettingsConfiguration : IEntityTypeConfiguration<BranchCalendarSettings>
{
    public void Configure(EntityTypeBuilder<BranchCalendarSettings> b)
    {
        b.ToTable("branch_calendar_settings", t =>
        {
            t.HasCheckConstraint("ck_branch_calendar_settings_days", "cardinality(\"SchoolDays\") > 0");
            t.HasCheckConstraint("ck_branch_calendar_settings_minutes", $"\"SchoolDayMinutes\" BETWEEN 1 AND {BranchCalendarSettings.SchoolDayMaxMinutes}");
        });
        b.HasKey(s => s.BranchId);
        b.Property(s => s.BranchId).ValueGeneratedNever();
        b.Property(s => s.Version).IsRowVersion().IsNotAudited();
    }
}

/// <summary>The migration adds <c>ex_days_off_no_overlap</c>: one Day off per branch and date.</summary>
internal sealed class DayOffConfiguration : IEntityTypeConfiguration<DayOff>
{
    public void Configure(EntityTypeBuilder<DayOff> b)
    {
        b.ToTable("days_off", t => t.HasCheckConstraint("ck_days_off_dates", "\"EndDate\" >= \"StartDate\""));
        b.HasKey(d => d.Id);
        b.Property(d => d.Id).ValueGeneratedNever();
        b.Property(d => d.NameAr).HasMaxLength(DayOff.NameMaxLength).IsRequired();
        b.Property(d => d.NameEn).HasMaxLength(DayOff.NameMaxLength).IsRequired();
        b.Property(d => d.LaterDays).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").HasConversion(
            days => JsonSerializer.Serialize(days, JsonSerializerOptions.Web),
            json => JsonSerializer.Deserialize<DaysOffLater[]>(json, JsonSerializerOptions.Web)!,
            new ValueComparer<IReadOnlyList<DaysOffLater>>(
                (x, other) => x == null ? other == null : other != null && x.SequenceEqual(other), days => days.Aggregate(0, HashCode.Combine), days => days))
            .IsNotAudited();
        b.Property(d => d.Version).IsRowVersion().IsNotAudited();
        b.HasIndex(d => new { d.BranchId, d.StartDate });
    }
}

internal sealed class GradeSubjectConfiguration : IEntityTypeConfiguration<GradeSubject>
{
    public void Configure(EntityTypeBuilder<GradeSubject> b)
    {
        b.ToTable("grade_subjects");
        b.HasKey(g => g.Id);
        b.Property(g => g.Id).ValueGeneratedNever();
        b.Property(g => g.Requirement).HasConversion<short>();
        b.Property(g => g.MaxMark).HasPrecision(6, 2).HasDefaultValue(100m);
        b.Property(g => g.PassMark).HasPrecision(6, 2).HasDefaultValue(60m);
        b.Property(g => g.CreditHours).HasPrecision(4, 2);
        b.Property(g => g.Weight).HasPrecision(6, 2);
        b.Property(g => g.ResultLayout).HasConversion<short?>();
        b.Property(g => g.Version).IsRowVersion().IsNotAudited();
        b.HasOne<Grade>().WithMany().HasForeignKey(g => g.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Subject>().WithMany().HasForeignKey(g => g.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Program>().WithMany().HasForeignKey(g => g.ProgramId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(g => new { g.GradeId, g.SubjectId, g.ProgramId }).IsUnique().AreNullsDistinct(false).HasDatabaseName("ux_grade_subjects");
        b.HasIndex(g => g.SubjectId);
        b.HasIndex(g => g.ProgramId);
    }
}

internal sealed class GradeSubjectComponentConfiguration : IEntityTypeConfiguration<GradeSubjectComponent>
{
    public void Configure(EntityTypeBuilder<GradeSubjectComponent> b)
    {
        b.ToTable("grade_subject_components");
        b.HasKey(c => c.Id);
        b.Property(c => c.Id).ValueGeneratedNever();
        b.Property(c => c.NameAr).HasMaxLength(GradeSubjectComponent.NameMaxLength).IsRequired();
        b.Property(c => c.NameEn).HasMaxLength(GradeSubjectComponent.NameMaxLength).IsRequired();
        b.Property(c => c.MaxMark).HasPrecision(6, 2);
        b.HasOne<GradeSubject>().WithMany().HasForeignKey(c => c.GradeSubjectId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(c => new { c.GradeSubjectId, c.Sequence });
    }
}

internal sealed class GradeSubjectPeriodConfiguration : IEntityTypeConfiguration<GradeSubjectPeriod>
{
    public void Configure(EntityTypeBuilder<GradeSubjectPeriod> b)
    {
        b.ToTable("grade_subject_periods");
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.Property(p => p.Requirement).HasConversion<short>();
        b.Property(p => p.Version).IsRowVersion().IsNotAudited();
        b.HasOne<GradeSubject>().WithMany().HasForeignKey(p => p.GradeSubjectId).OnDelete(DeleteBehavior.Cascade);

        // A term a period starts or ends in cannot be deleted (education.terms.in_use).
        b.HasOne<AcademicTerm>().WithMany().HasForeignKey(p => p.StartTermId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AcademicTerm>().WithMany().HasForeignKey(p => p.EndTermId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(p => p.GradeSubjectId);
    }
}

internal sealed class GroupConfiguration : IEntityTypeConfiguration<Group>
{
    public void Configure(EntityTypeBuilder<Group> b)
    {
        b.ToTable("groups", t =>
        {
            t.HasCheckConstraint("ck_groups_capacity", "\"Capacity\" BETWEEN 1 AND 100");
            t.HasCheckConstraint("ck_groups_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
        });
        b.HasKey(g => g.Id);
        b.Property(g => g.Id).ValueGeneratedNever();
        b.Property(g => g.Code).HasMaxLength(Group.CodeMaxLength).IsRequired();
        b.Property(g => g.NameAr).HasMaxLength(Group.NameMaxLength).IsRequired();
        b.Property(g => g.NameEn).HasMaxLength(Group.NameMaxLength).IsRequired();
        b.Property(g => g.DescriptionAr).HasMaxLength(2000);
        b.Property(g => g.DescriptionEn).HasMaxLength(2000);
        b.Property(g => g.Domains).HasColumnType("jsonb").IsRequired();
        b.Property(g => g.Status).HasConversion<short>();
        b.Property(g => g.Version).IsRowVersion().IsNotAudited();
        b.HasOne<AcademicYear>().WithMany().HasForeignKey(g => g.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Program>().WithMany().HasForeignKey(g => g.ProgramId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Stage>().WithMany().HasForeignKey(g => g.StageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Grade>().WithMany().HasForeignKey(g => g.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(g => new { g.BranchId, g.AcademicYearId, g.Code }).IsUnique();
        b.HasIndex(g => new { g.BranchId, g.AcademicYearId, g.Status });
        b.HasIndex(g => g.ProgramId);
        b.HasIndex(g => g.StageId);
        b.HasIndex(g => g.GradeId);
    }
}
