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
                "(\"Status\" IN ('Published', 'Replaced', 'Withdrawn')) = (\"Snapshot\" IS NOT NULL) AND (\"Snapshot\" IS NULL) = (\"PublishedBy\" IS NULL) "
                + "AND (\"Snapshot\" IS NULL) = (\"PublishedAt\" IS NULL) AND (\"Snapshot\" IS NULL OR \"OverallComment\" IS NOT NULL)");
            t.HasCheckConstraint("ck_progress_reports_replaced", "(\"Status\" = 'Replaced') = (\"ReplacedAt\" IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_progress_reports_withdrawn",
                "(\"Status\" = 'Withdrawn') = (\"WithdrawnAt\" IS NOT NULL) AND (\"WithdrawnAt\" IS NULL) = (\"WithdrawnBy\" IS NULL) "
                + "AND (\"WithdrawnAt\" IS NULL) = (\"WithdrawReason\" IS NULL)");

            // By a person with a reason, or by the system with a code.
            t.HasCheckConstraint(
                "ck_progress_reports_discarded",
                "(\"Status\" = 'Discarded') = (\"DiscardedAt\" IS NOT NULL) AND (\"DiscardReason\" IS NULL) = (\"DiscardedBy\" IS NULL) "
                + "AND num_nonnulls(\"DiscardReason\", \"DiscardCode\") = num_nonnulls(\"DiscardedAt\")");
            t.HasCheckConstraint(
                "ck_progress_reports_term",
                "num_nonnulls(\"TermId\", \"TermNameAr\", \"TermNameEn\", \"TermYearAr\", \"TermYearEn\") = CASE WHEN \"Kind\" = 'Term' THEN 5 ELSE 0 END");
            t.HasCheckConstraint(
                "ck_progress_reports_version",
                "\"VersionNumber\" >= 1 AND (\"FollowsId\" IS NULL) = (\"VersionNumber\" = 1) AND (\"FollowsId\" IS NULL) = (\"RootId\" = \"Id\")");
            t.HasCheckConstraint(
                "ck_progress_reports_iep_reopened",
                "(\"IepReopenedAt\" IS NULL) = (\"IepReopeningReason\" IS NULL) "
                + "AND (\"IepReopenedAt\" IS NULL OR \"Kind\" = 'Final' AND \"Snapshot\" IS NOT NULL)");
        });
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.DiscardCode).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.Snapshot).HasColumnType("jsonb");
        b.Property(r => r.Version).IsRowVersion();
        b.Ignore(r => r.Period);
        b.Ignore(r => r.Term);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(r => r.IepId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(r => r.Comments).WithOne().HasForeignKey(c => c.ReportId);
        b.HasMany(r => r.Notes).WithOne().HasForeignKey(n => n.ReportId);

        // The root is only a value: with a key of its own the first version would name itself.
        b.HasOne<ProgressReport>().WithMany().HasForeignKey(r => r.FollowsId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(r => r.IepId);
        b.HasIndex(r => r.FollowsId);
        b.HasIndex(r => r.RootId);

        // The system prepares the report of a term once.
        b.HasIndex(r => new { r.IepId, r.TermId }, "ux_progress_reports_one_of_a_term").IsUnique()
            .HasFilter("\"TermId\" IS NOT NULL AND \"FollowsId\" IS NULL");
        b.HasIndex(r => r.FollowsId, "ux_progress_reports_one_draft_after").IsUnique().HasFilter("\"Status\" = 'Draft'");
        b.HasIndex(r => r.RootId, "ux_progress_reports_one_published").IsUnique().HasFilter("\"Status\" = 'Published'");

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
