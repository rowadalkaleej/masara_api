using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Students.Domain.Enrolments;
using Students.Domain.Lists;
using Students.Domain.Scores;
using Students.Domain.Students;

namespace Students.Infrastructure.Persistence.Configurations;

// Students plan ST5: marks (layouts A, B), mastery levels (C) and year results. Grade subjects, components and terms
// live in Education: referenced by id, checked in code.

internal sealed class MasteryLevelConfiguration : IEntityTypeConfiguration<MasteryLevel>
{
    public void Configure(EntityTypeBuilder<MasteryLevel> b)
    {
        b.ToTable("mastery_levels");
        b.HasKey(n => n.Id);
        b.Property(n => n.Code).HasMaxLength(30);
        b.Property(n => n.NameAr).HasMaxLength(100);
        b.Property(n => n.NameEn).HasMaxLength(100);
        b.Property(n => n.MinPercent).HasPrecision(5, 2);
        b.HasIndex(n => n.Code).IsUnique();
    }
}

internal sealed class GeneralGradeConfiguration : IEntityTypeConfiguration<GeneralGrade>
{
    public void Configure(EntityTypeBuilder<GeneralGrade> b)
    {
        b.ToTable("general_grades");
        b.HasKey(n => n.Id);
        b.Property(n => n.Code).HasMaxLength(30);
        b.Property(n => n.NameAr).HasMaxLength(100);
        b.Property(n => n.NameEn).HasMaxLength(100);
        b.Property(n => n.MinPercent).HasPrecision(5, 2);
        b.Property(n => n.Points).HasPrecision(4, 2);
        b.HasIndex(n => n.Code).IsUnique();
    }
}

internal static class ScoreEntryMapping
{
    public static void Common<T>(EntityTypeBuilder<T> b, string table)
        where T : ScoreEntryBase
    {
        b.ToTable(table);
        b.HasKey(s => s.Id);
        b.Property(s => s.Status).HasConversion<short>();
        b.Property(s => s.Version).IsRowVersion();
        b.HasOne<Enrolment>().WithMany().HasForeignKey(s => s.EnrolmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Student>().WithMany().HasForeignKey(s => s.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(s => new { s.StudentId, s.TermId });
        b.HasIndex(s => new { s.GradeSubjectId, s.TermId });
    }
}

internal sealed class SubjectScoreConfiguration : IEntityTypeConfiguration<SubjectScore>
{
    public void Configure(EntityTypeBuilder<SubjectScore> b)
    {
        ScoreEntryMapping.Common(b, "subject_scores");
        b.Property(s => s.Mark).HasPrecision(6, 2);
        b.HasIndex(s => new { s.EnrolmentId, s.GradeSubjectId, s.ComponentId }).IsUnique();
    }
}

internal sealed class SubjectTermLevelConfiguration : IEntityTypeConfiguration<SubjectTermLevel>
{
    public void Configure(EntityTypeBuilder<SubjectTermLevel> b)
    {
        ScoreEntryMapping.Common(b, "subject_term_levels");
        b.HasOne<MasteryLevel>().WithMany().HasForeignKey(s => s.MasteryLevelId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(s => new { s.EnrolmentId, s.GradeSubjectId, s.TermId, s.Period }).IsUnique();
    }
}

internal sealed class YearResultConfiguration : IEntityTypeConfiguration<YearResult>
{
    public void Configure(EntityTypeBuilder<YearResult> b)
    {
        b.ToTable("year_results");
        b.HasKey(r => r.Id);
        b.Property(r => r.ConductMark).HasPrecision(6, 2);
        b.Property(r => r.TotalWeighted).HasPrecision(8, 2);
        b.Property(r => r.Average).HasPrecision(5, 2);
        b.Property(r => r.Gpa).HasPrecision(4, 2);
        b.Property(r => r.AttendanceNote).HasMaxLength(YearResult.NoteMaxLength);
        b.Property(r => r.GeneralNote).HasMaxLength(YearResult.NoteMaxLength);
        b.Property(r => r.Result).HasConversion<short?>();
        b.Property(r => r.Status).HasConversion<short>();
        b.Property(r => r.Version).IsRowVersion();
        b.HasOne<Student>().WithMany().HasForeignKey(r => r.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Enrolment>().WithMany().HasForeignKey(r => r.EnrolmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<GeneralGrade>().WithMany().HasForeignKey(r => r.GeneralGradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(r => new { r.StudentId, r.AcademicYearId }).IsUnique();
    }
}
