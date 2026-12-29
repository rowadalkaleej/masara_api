using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

/// <summary>The question lives in the catalog, within its form: referenced by id, with a copy of its wording.</summary>
internal sealed class SessionAnswerConfiguration : IEntityTypeConfiguration<SessionAnswer>
{
    public void Configure(EntityTypeBuilder<SessionAnswer> b)
    {
        // One answer for each question in a session.
        b.ToTable("iep_session_answers");
        b.HasKey(a => new { a.SessionId, a.QuestionId });
        b.Property(a => a.QuestionId).ValueGeneratedNever();
        b.Property(a => a.Timing).HasConversion<string>().HasMaxLength(30);
    }
}

internal sealed class RequiredFileConfiguration : IEntityTypeConfiguration<RequiredFile>
{
    public void Configure(EntityTypeBuilder<RequiredFile> b)
    {
        // A Planned session can be removed, and takes them along.
        b.ToTable("iep_session_required_files");
        b.HasKey(f => f.Id);
        b.Property(f => f.Id).ValueGeneratedNever();
        b.Property(f => f.Kind).HasConversion<string>().HasMaxLength(20);
        b.HasOne<Session>().WithMany().HasForeignKey(f => f.SessionId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(f => f.SessionId);
    }
}

internal sealed class SessionFileConfiguration : IEntityTypeConfiguration<SessionFile>
{
    public void Configure(EntityTypeBuilder<SessionFile> b)
    {
        b.ToTable("iep_session_files", t =>
            t.HasCheckConstraint("ck_iep_session_files_removed", "(\"RemovedAt\" IS NULL) = (\"RemovedBy\" IS NULL)"));
        b.HasKey(f => f.Id);
        b.Property(f => f.Id).ValueGeneratedNever();
        b.Property(f => f.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(f => f.FileName).HasMaxLength(IepFile.FileNameMaxLength);
        b.Property(f => f.ContentType).HasMaxLength(100);
        b.Property(f => f.StorageKey).HasMaxLength(300);
        b.HasOne<Session>().WithMany().HasForeignKey(f => f.SessionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(f => f.SessionId);
    }
}

internal sealed class SessionFileOpeningConfiguration : IEntityTypeConfiguration<SessionFileOpening>
{
    public void Configure(EntityTypeBuilder<SessionFileOpening> b)
    {
        // The log outlives a file that is removed before the signature, so it has no foreign key.
        b.ToTable("iep_session_file_openings");
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.Property(o => o.FileId).HasColumnName("SessionFileId");
        b.Property(o => o.Kind).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(o => o.FileId);
        b.HasIndex(o => o.StudentId);
    }
}

internal sealed class SessionFileRemovalConfiguration : IEntityTypeConfiguration<SessionFileRemoval>
{
    public void Configure(EntityTypeBuilder<SessionFileRemoval> b)
    {
        // Decided as a change of a session is. Of a file that was removed before the content was kept there is no row, so it has no foreign key to that.
        b.ToTable("iep_session_file_removals", t =>
            t.HasCheckConstraint(
                "ck_iep_session_file_removals_decided",
                "(\"Status\" IN ('Accepted', 'Rejected')) = (\"DecidedAt\" IS NOT NULL) "
                + "AND (\"DecidedBy\" IS NULL) = (\"DecidedAt\" IS NULL OR \"RejectCode\" IS NOT NULL) "
                + "AND (\"Status\" = 'Rejected') = (\"RejectReason\" IS NOT NULL OR \"RejectCode\" IS NOT NULL) "
                + "AND (\"RejectReason\" IS NULL OR \"RejectCode\" IS NULL)"));
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.RejectCode).HasConversion<string>().HasMaxLength(20);
        b.HasOne<Session>().WithMany().HasForeignKey(r => r.SessionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(r => r.SessionId);

        // One that waits for each file. The lock of the student's IEPs sees to it first.
        b.HasIndex(r => r.FileId, "ux_iep_session_file_removals_one_waiting").IsUnique().HasFilter("\"Status\" = 'Waiting'");
        b.HasIndex(r => r.FileId);
    }
}
