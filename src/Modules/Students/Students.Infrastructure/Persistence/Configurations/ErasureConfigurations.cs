using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Students.Domain.Erasure;
using Students.Domain.Lists;
using Students.Domain.Students;

namespace Students.Infrastructure.Persistence.Configurations;

// Erased students (masara_docs, ADR 1). None of these has a foreign key to a table with students in it.

internal sealed class AnonymousStudentConfiguration : IEntityTypeConfiguration<AnonymousStudent>
{
    public void Configure(EntityTypeBuilder<AnonymousStudent> b)
    {
        b.ToTable("anonymous_students");
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.Gender).HasConversion<short>();
        b.Property(s => s.City).HasMaxLength(Student.TextMaxLength);
        b.Property(s => s.Broadness).HasConversion<short>();
    }
}

internal sealed class AnonymousEnrolmentConfiguration : IEntityTypeConfiguration<AnonymousEnrolment>
{
    public void Configure(EntityTypeBuilder<AnonymousEnrolment> b)
    {
        b.ToTable("anonymous_enrolments");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Status).HasConversion<short>();
        b.HasOne<AnonymousStudent>().WithMany().HasForeignKey(e => e.AnonymousStudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => e.AcademicYearId);
    }
}

internal sealed class AnonymousMarkConfiguration : IEntityTypeConfiguration<AnonymousMark>
{
    public void Configure(EntityTypeBuilder<AnonymousMark> b)
    {
        b.ToTable("anonymous_marks");
        b.HasKey(m => m.Id);
        b.Property(m => m.Id).ValueGeneratedNever();
        b.Property(m => m.MaxMark).HasPrecision(6, 2);
        b.Property(m => m.Mark).HasPrecision(6, 2);
        b.Property(m => m.Status).HasConversion<short>();
        b.HasOne<AnonymousStudent>().WithMany().HasForeignKey(m => m.AnonymousStudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<MasteryLevel>().WithMany().HasForeignKey(m => m.MasteryLevelId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(m => m.AcademicYearId);
    }
}

internal sealed class AnonymousYearResultConfiguration : IEntityTypeConfiguration<AnonymousYearResult>
{
    public void Configure(EntityTypeBuilder<AnonymousYearResult> b)
    {
        b.ToTable("anonymous_year_results");
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.ConductMark).HasPrecision(6, 2);
        b.Property(r => r.TotalWeighted).HasPrecision(8, 2);
        b.Property(r => r.Average).HasPrecision(5, 2);
        b.Property(r => r.Gpa).HasPrecision(4, 2);
        b.Property(r => r.Result).HasConversion<short?>();
        b.Property(r => r.Status).HasConversion<short>();
        b.HasOne<AnonymousStudent>().WithMany().HasForeignKey(r => r.AnonymousStudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GeneralGrade>().WithMany().HasForeignKey(r => r.GeneralGradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(r => r.AcademicYearId);
    }
}

internal sealed class StudentErasureRecordConfiguration : IEntityTypeConfiguration<StudentErasureRecord>
{
    public void Configure(EntityTypeBuilder<StudentErasureRecord> b)
    {
        b.ToTable("erasures", t => t.HasCheckConstraint("ck_erasures_parts", "\"Rest\" OR \"Medical\""));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Reason).HasMaxLength(StudentErasureRecord.ReasonMaxLength);
        b.HasIndex(e => e.StudentId);
    }
}

internal sealed class FileToDeleteConfiguration : IEntityTypeConfiguration<FileToDelete>
{
    public void Configure(EntityTypeBuilder<FileToDelete> b)
    {
        b.ToTable("files_to_delete");
        b.HasKey(f => f.StorageKey);
        b.Property(f => f.StorageKey).HasMaxLength(FileToDelete.KeyMaxLength);
    }
}
