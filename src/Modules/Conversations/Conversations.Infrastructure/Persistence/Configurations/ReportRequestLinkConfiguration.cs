using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Conversations.Infrastructure.Persistence.Configurations;

/// <summary>The report lives in Iep: referenced by id, checked in code.</summary>
internal sealed class ReportRequestLinkConfiguration : IEntityTypeConfiguration<ReportRequestLink>
{
    public void Configure(EntityTypeBuilder<ReportRequestLink> b)
    {
        b.ToTable("report_request_links");
        b.HasKey(l => l.Id);
        b.Property(l => l.Id).ValueGeneratedNever();
        b.HasOne<Conversation>().WithMany().HasForeignKey(l => l.ConversationId).OnDelete(DeleteBehavior.Cascade);

        // A report is linked to a request once at a time. The second index is for reading all there were.
        b.HasIndex(l => new { l.ConversationId, l.ReportId }, "IX_report_request_links_standing").IsUnique().HasFilter("\"RemovedAt\" IS NULL");
        b.HasIndex(l => l.ConversationId);
    }
}

internal sealed class ReportRequestReadConfiguration : IEntityTypeConfiguration<ReportRequestRead>
{
    public void Configure(EntityTypeBuilder<ReportRequestRead> b)
    {
        b.ToTable("report_request_reads");
        b.HasKey(r => new { r.ConversationId, r.UserId });
        b.HasOne<Conversation>().WithMany().HasForeignKey(r => r.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}
