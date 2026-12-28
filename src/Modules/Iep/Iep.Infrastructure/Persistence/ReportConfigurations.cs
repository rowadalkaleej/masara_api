using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

/// <summary>The people live in Identity's schema: referenced by id. What is stored of a published report names no catalog entry.</summary>
internal sealed class ProgressReportConfiguration : IEntityTypeConfiguration<ProgressReport>
{
    public void Configure(EntityTypeBuilder<ProgressReport> b)
    {
        b.ToTable("progress_reports", t =>
        {
            t.HasCheckConstraint("ck_progress_reports_period", "\"LastDay\" >= \"FirstDay\"");

            // What belongs to a state is there in it, and only then.
            t.HasCheckConstraint(
                "ck_progress_reports_published",
                "(\"Status\" = 'Published') = (\"Snapshot\" IS NOT NULL) AND (\"Snapshot\" IS NULL) = (\"PublishedBy\" IS NULL) "
                + "AND (\"Snapshot\" IS NULL) = (\"PublishedAt\" IS NULL) AND (\"Status\" <> 'Published' OR \"OverallComment\" IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_progress_reports_discarded",
                "(\"Status\" = 'Discarded') = (\"DiscardReason\" IS NOT NULL) AND (\"DiscardReason\" IS NULL) = (\"DiscardedBy\" IS NULL) "
                + "AND (\"DiscardReason\" IS NULL) = (\"DiscardedAt\" IS NULL)");
        });
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.Snapshot).HasColumnType("jsonb");
        b.Property(r => r.Version).IsRowVersion();
        b.Ignore(r => r.Period);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(r => r.IepId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(r => r.Comments).WithOne().HasForeignKey(c => c.ReportId);
        b.HasMany(r => r.Notes).WithOne().HasForeignKey(n => n.ReportId);

        // For "report to publish".
        b.HasIndex(r => r.CreatedAt).HasFilter("\"Status\" = 'Draft'");
    }
}

internal sealed class ReportCommentConfiguration : IEntityTypeConfiguration<ReportComment>
{
    public void Configure(EntityTypeBuilder<ReportComment> b) => b.IsTextOfAReport("report_comments");
}

internal sealed class ReportNoteConfiguration : IEntityTypeConfiguration<ReportNote>
{
    public void Configure(EntityTypeBuilder<ReportNote> b) => b.IsTextOfAReport("report_notes");
}

internal sealed class ReportOpeningConfiguration : IEntityTypeConfiguration<ReportOpening>
{
    public void Configure(EntityTypeBuilder<ReportOpening> b)
    {
        // One for each guardian, also when two requests come at the same time.
        b.ToTable("report_openings");
        b.HasKey(o => new { o.ReportId, o.GuardianId });
        b.HasOne<ProgressReport>().WithMany().HasForeignKey(o => o.ReportId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal static class ReportTextConfiguration
{
    /// <summary>The key keeps one for each objective.</summary>
    public static void IsTextOfAReport<T>(this EntityTypeBuilder<T> b, string table)
        where T : ReportText
    {
        b.ToTable(table);
        b.HasKey(t => new { t.ReportId, t.ObjectiveId });
        b.Property(t => t.ObjectiveId).ValueGeneratedNever();
        b.HasOne<IepObjective>().WithMany().HasForeignKey(t => t.ObjectiveId).OnDelete(DeleteBehavior.Restrict);
    }
}
