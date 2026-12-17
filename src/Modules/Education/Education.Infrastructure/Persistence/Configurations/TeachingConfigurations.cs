using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Domain.Structure;
using Education.Domain.Teaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Education.Infrastructure.Persistence.Configurations;

internal sealed class TeacherSubjectConfiguration : IEntityTypeConfiguration<TeacherSubject>
{
    public void Configure(EntityTypeBuilder<TeacherSubject> b)
    {
        b.ToTable("teacher_subjects");
        b.HasKey(t => new { t.UserId, t.SubjectId });
        b.HasOne<Subject>().WithMany().HasForeignKey(t => t.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(t => t.SubjectId);
        // At most one main subject per teacher.
        b.HasIndex(t => t.UserId, "ux_teacher_subjects_primary").IsUnique().HasFilter("\"IsPrimary\"");
    }
}

internal sealed class TeacherGradeConfiguration : IEntityTypeConfiguration<TeacherGrade>
{
    public void Configure(EntityTypeBuilder<TeacherGrade> b)
    {
        b.ToTable("teacher_grades");
        b.HasKey(t => new { t.UserId, t.GradeId });
        b.HasOne<Grade>().WithMany().HasForeignKey(t => t.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(t => t.GradeId);
    }
}

internal sealed class TeacherSpecializationConfiguration : IEntityTypeConfiguration<TeacherSpecialization>
{
    public void Configure(EntityTypeBuilder<TeacherSpecialization> b)
    {
        b.ToTable("teacher_specializations");
        b.HasKey(t => new { t.UserId, t.SpecializationId });
        b.HasOne<Specialization>().WithMany().HasForeignKey(t => t.SpecializationId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(t => t.SpecializationId);
    }
}

/// <summary>Diagnoses live in another schema: referenced by id, checked through the directory.</summary>
internal sealed class TeacherDiagnosisConfiguration : IEntityTypeConfiguration<TeacherDiagnosis>
{
    public void Configure(EntityTypeBuilder<TeacherDiagnosis> b)
    {
        b.ToTable("teacher_diagnoses");
        b.HasKey(t => new { t.UserId, t.DiagnosisId });
        b.HasIndex(t => t.DiagnosisId);
    }
}

internal sealed class TeachingAssignmentConfiguration : IEntityTypeConfiguration<TeachingAssignment>
{
    public void Configure(EntityTypeBuilder<TeachingAssignment> b)
    {
        b.ToTable("teaching_assignments", t => t.HasCheckConstraint("ck_teaching_assignments_kind",
            "(\"Kind\" = 1 AND \"GradeSubjectId\" IS NOT NULL) OR (\"Kind\" = 2 AND \"GroupId\" IS NOT NULL AND \"GradeSubjectId\" IS NULL)"));
        b.HasKey(a => a.Id);
        b.Property(a => a.Kind).HasConversion<short>();
        b.Property(a => a.Role).HasConversion<short>();
        b.Property(a => a.Note).HasMaxLength(TeachingAssignment.NoteMaxLength);
        b.Property(a => a.Version).IsRowVersion();
        b.HasOne<AcademicYear>().WithMany().HasForeignKey(a => a.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GradeSubject>().WithMany().HasForeignKey(a => a.GradeSubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Grade>().WithMany().HasForeignKey(a => a.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Subject>().WithMany().HasForeignKey(a => a.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Group>().WithMany().HasForeignKey(a => a.GroupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AcademicTerm>().WithMany().HasForeignKey(a => a.StartTermId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AcademicTerm>().WithMany().HasForeignKey(a => a.EndTermId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(a => new { a.UserId, a.AcademicYearId });
        b.HasIndex(a => new { a.BranchId, a.AcademicYearId, a.GradeId, a.SubjectId });
    }
}
