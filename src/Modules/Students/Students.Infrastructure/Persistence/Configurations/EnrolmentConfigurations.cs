using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Students.Domain.Enrolments;
using Students.Domain.Students;

namespace Students.Infrastructure.Persistence.Configurations;

/// <summary>Years, terms, grades, groups and programmes live in Education: referenced by id, checked in code.</summary>
internal sealed class EnrolmentConfiguration : IEntityTypeConfiguration<Enrolment>
{
    public void Configure(EntityTypeBuilder<Enrolment> b)
    {
        b.ToTable("enrolments");
        b.HasKey(e => e.Id);
        b.Property(e => e.Status).HasConversion<short>();
        b.Property(e => e.StudySystem).HasMaxLength(Enrolment.StudySystemMaxLength);
        b.Property(e => e.Version).IsRowVersion();
        b.HasOne<Student>().WithMany().HasForeignKey(e => e.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(e => new { e.StudentId, e.AcademicYearId });
        b.HasIndex(e => new { e.BranchId, e.AcademicYearId, e.GroupId });
        // Score sheets and group results read a group's enrolments in a year without the branch (review fix).
        b.HasIndex(e => new { e.GroupId, e.AcademicYearId });
        b.HasIndex(e => e.GradeId);
        b.HasIndex(e => e.ProgramId);
    }
}
