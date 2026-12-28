using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Students.Domain.Erasure;
using Students.Domain.Lists;
using Students.Domain.Students;

namespace Students.Infrastructure.Persistence.Configurations;

// Erased students (masara_docs, ADR 1). But for file_changes, which goes with the student, none of these has a foreign key to a table with students in it.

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

internal sealed class ErasureRequestConfiguration : IEntityTypeConfiguration<ErasureRequest>
{
    public const string OneOpenIndex = "ix_erasure_requests_one_open";

    public void Configure(EntityTypeBuilder<ErasureRequest> b)
    {
        b.ToTable("erasure_requests", t =>
        {
            t.HasCheckConstraint("ck_erasure_requests_refusal", "(\"RefusalReason\" IS NOT NULL) = (\"Decision\" IS NOT DISTINCT FROM 2)");
            t.HasCheckConstraint("ck_erasure_requests_contact", "\"Decision\" IS NULL OR \"Contact\" IS NULL");
        });
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.AskedBy).HasConversion<short>();
        b.Property(r => r.Name).HasMaxLength(ErasureRequest.NameMaxLength);
        b.Property(r => r.Relation).HasMaxLength(ErasureRequest.RelationMaxLength);
        b.Property(r => r.Contact).HasMaxLength(ErasureRequest.ContactMaxLength);
        b.Property(r => r.GuardianshipProof).HasMaxLength(ErasureRequest.TextMaxLength);
        b.Property(r => r.ExtensionReason).HasMaxLength(ErasureRequest.ExtensionReasonMaxLength);
        b.Property(r => r.ExtensionTelling).HasConversion<short?>();
        b.Property(r => r.Decision).HasConversion<short?>();
        b.Property(r => r.RefusalReason).HasConversion<short?>();
        b.Property(r => r.DecisionNote).HasMaxLength(ErasureRequest.TextMaxLength);
        b.Property(r => r.DecisionTelling).HasConversion<short?>();
        b.Property(r => r.Version).IsRowVersion();
        b.HasIndex(r => r.StudentId);
        b.HasIndex(r => r.StudentId, OneOpenIndex).IsUnique().HasFilter("\"Decision\" IS NULL");
        b.HasIndex(r => r.DueOn);
    }
}

internal sealed class ErasureMessageConfiguration : IEntityTypeConfiguration<ErasureMessage>
{
    public void Configure(EntityTypeBuilder<ErasureMessage> b)
    {
        b.ToTable("erasure_messages");
        b.HasKey(m => m.Id);
        b.Property(m => m.Id).ValueGeneratedNever();
        b.Property(m => m.Type).HasConversion<short>();
        b.Property(m => m.Contact).HasMaxLength(ErasureRequest.ContactMaxLength);
        b.Property(m => m.RefusalReason).HasConversion<short?>();
        b.Property(m => m.ExtensionReason).HasMaxLength(ErasureRequest.ExtensionReasonMaxLength);
        b.HasOne<ErasureRequest>().WithMany().HasForeignKey(m => m.RequestId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ErasureHoldConfiguration : IEntityTypeConfiguration<ErasureHold>
{
    public const string OneOpenIndex = "ix_erasure_holds_one_open";

    public void Configure(EntityTypeBuilder<ErasureHold> b)
    {
        b.ToTable("erasure_holds");
        b.HasKey(h => h.Id);
        b.Property(h => h.Id).ValueGeneratedNever();
        b.Property(h => h.Reason).HasConversion<short>();
        b.Property(h => h.Note).HasMaxLength(ErasureRequest.TextMaxLength);
        b.HasIndex(h => h.StudentId);
        b.HasIndex(h => h.StudentId, OneOpenIndex).IsUnique().HasFilter("\"LiftedAt\" IS NULL");
    }
}

internal sealed class StudentFileChangeConfiguration : IEntityTypeConfiguration<StudentFileChange>
{
    public void Configure(EntityTypeBuilder<StudentFileChange> b)
    {
        b.ToTable("file_changes");
        b.HasKey(c => c.StudentId);
        b.Property(c => c.StudentId).ValueGeneratedNever();
        b.HasOne<Student>().WithOne().HasForeignKey<StudentFileChange>(c => c.StudentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ErasureYearNoticeConfiguration : IEntityTypeConfiguration<ErasureYearNotice>
{
    public void Configure(EntityTypeBuilder<ErasureYearNotice> b)
    {
        b.ToTable("erasure_year_notices");
        b.HasKey(n => n.Year);
        b.Property(n => n.Year).ValueGeneratedNever();
    }
}

internal sealed class ErasureLedgerMarkConfiguration : IEntityTypeConfiguration<ErasureLedgerMark>
{
    public void Configure(EntityTypeBuilder<ErasureLedgerMark> b)
    {
        b.ToTable("erasure_ledger_marks", t => t.HasCheckConstraint("ck_erasure_ledger_marks_one", "\"Id\" = 1"));
        b.HasKey(m => m.Id);
        b.Property(m => m.Id).ValueGeneratedNever();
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
