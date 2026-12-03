using BuildingBlocks.Auditing;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Domain.Structure;
using Microsoft.EntityFrameworkCore;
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
        b.HasIndex(y => new { y.CompanyId, y.StartDate });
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
        b.HasIndex(t => new { t.AcademicYearId, t.BranchId, t.Sequence }).IsUnique().AreNullsDistinct(false).HasDatabaseName("ux_academic_terms_sequence");
    }
}

internal sealed class BranchAcademicYearConfiguration : IEntityTypeConfiguration<BranchAcademicYear>
{
    public void Configure(EntityTypeBuilder<BranchAcademicYear> b)
    {
        b.ToTable("branch_academic_years");
        b.HasKey(y => y.Id);
        b.Property(y => y.Id).ValueGeneratedNever();
        b.Property(y => y.Status).HasConversion<short>();
        b.Property(y => y.Version).IsRowVersion().IsNotAudited();
        b.HasOne<AcademicYear>().WithMany().HasForeignKey(y => y.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(y => new { y.BranchId, y.AcademicYearId }).IsUnique();
        b.HasIndex(y => y.BranchId).IsUnique().HasFilter("\"Status\" = 1").HasDatabaseName("ux_branch_current_year");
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
        b.Property(g => g.Version).IsRowVersion().IsNotAudited();
        b.HasOne<Grade>().WithMany().HasForeignKey(g => g.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Subject>().WithMany().HasForeignKey(g => g.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Program>().WithMany().HasForeignKey(g => g.ProgramId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(g => new { g.GradeId, g.SubjectId, g.ProgramId }).IsUnique().AreNullsDistinct(false).HasDatabaseName("ux_grade_subjects");
        b.HasIndex(g => g.SubjectId);
        b.HasIndex(g => g.ProgramId);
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

internal sealed class BranchOfferingConfiguration : IEntityTypeConfiguration<BranchOffering>
{
    public void Configure(EntityTypeBuilder<BranchOffering> b)
    {
        b.ToTable("branch_offerings", t => t.HasCheckConstraint("ck_branch_offerings_target",
            "(\"Kind\" = 0 AND \"StageId\" IS NOT NULL AND num_nonnulls(\"GradeId\", \"SubjectId\", \"ProgramId\", \"GradeSubjectId\") = 0)"
            + " OR (\"Kind\" = 1 AND \"GradeId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"SubjectId\", \"ProgramId\", \"GradeSubjectId\") = 0)"
            + " OR (\"Kind\" = 2 AND \"SubjectId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"ProgramId\", \"GradeSubjectId\") = 0)"
            + " OR (\"Kind\" = 3 AND \"ProgramId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"SubjectId\", \"GradeSubjectId\") = 0)"
            + " OR (\"Kind\" = 4 AND \"GradeSubjectId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"SubjectId\", \"ProgramId\") = 0)"));
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.Property(o => o.Kind).HasConversion<short>();
        b.Property(o => o.Status).HasConversion<short>();
        b.Property(o => o.NoteAr).HasMaxLength(500);
        b.Property(o => o.NoteEn).HasMaxLength(500);
        b.Property(o => o.Version).IsRowVersion().IsNotAudited();
        b.Property(o => o.DefinitionId)
            .HasComputedColumnSql("coalesce(\"StageId\", \"GradeId\", \"SubjectId\", \"ProgramId\", \"GradeSubjectId\")", stored: true)
            .IsNotAudited();
        b.HasOne<Stage>().WithMany().HasForeignKey(o => o.StageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Grade>().WithMany().HasForeignKey(o => o.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Subject>().WithMany().HasForeignKey(o => o.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Program>().WithMany().HasForeignKey(o => o.ProgramId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GradeSubject>().WithMany().HasForeignKey(o => o.GradeSubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(o => new { o.BranchId, o.Kind, o.DefinitionId, o.AcademicYearId }).IsUnique().AreNullsDistinct(false).HasDatabaseName("ux_branch_offerings");
        b.HasIndex(o => new { o.Kind, o.DefinitionId });
    }
}

internal sealed class FacilityConfiguration : IEntityTypeConfiguration<Facility>
{
    public void Configure(EntityTypeBuilder<Facility> b)
    {
        b.ToTable("facilities", t =>
        {
            t.HasCheckConstraint("ck_facilities_capacity", "\"Capacity\" BETWEEN 1 AND 500");
            t.HasCheckConstraint("ck_facilities_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
        });
        b.HasKey(f => f.Id);
        b.Property(f => f.Id).ValueGeneratedNever();
        b.Property(f => f.Code).HasMaxLength(Facility.CodeMaxLength).IsRequired();
        b.Property(f => f.NameAr).HasMaxLength(Facility.NameMaxLength).IsRequired();
        b.Property(f => f.NameEn).HasMaxLength(Facility.NameMaxLength).IsRequired();
        b.Property(f => f.Building).HasMaxLength(Facility.LocationMaxLength);
        b.Property(f => f.Floor).HasMaxLength(Facility.LocationMaxLength);
        b.Property(f => f.Room).HasMaxLength(Facility.LocationMaxLength);
        b.Property(f => f.AccessibilityNotesAr).HasMaxLength(Facility.TextMaxLength);
        b.Property(f => f.AccessibilityNotesEn).HasMaxLength(Facility.TextMaxLength);
        b.Property(f => f.EquipmentAr).HasMaxLength(Facility.TextMaxLength);
        b.Property(f => f.EquipmentEn).HasMaxLength(Facility.TextMaxLength);
        b.Property(f => f.DescriptionAr).HasMaxLength(Facility.TextMaxLength);
        b.Property(f => f.DescriptionEn).HasMaxLength(Facility.TextMaxLength);
        b.Property(f => f.UnavailableReasonAr).HasMaxLength(500);
        b.Property(f => f.UnavailableReasonEn).HasMaxLength(500);
        b.Property(f => f.Status).HasConversion<short>();
        b.Property(f => f.Version).IsRowVersion().IsNotAudited();
        b.HasIndex(f => new { f.BranchId, f.Code }).IsUnique();
        b.HasIndex(f => new { f.Status, f.UnavailableUntil });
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
        b.HasOne<Facility>().WithMany().HasForeignKey(g => g.DefaultFacilityId).OnDelete(DeleteBehavior.Restrict);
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
