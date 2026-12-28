using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Conversations.Infrastructure.Persistence.Configurations;

/// <summary>The report lives in Iep: referenced by id, checked in code.</summary>
internal sealed class ReportDiscussionConfiguration : IEntityTypeConfiguration<ReportDiscussion>
{
    public void Configure(EntityTypeBuilder<ReportDiscussion> b)
    {
        b.ToTable("report_discussions");
        b.HasKey(d => d.ConversationId);
        b.Property(d => d.ConversationId).ValueGeneratedNever();
        b.HasOne<Conversation>().WithOne().HasForeignKey<ReportDiscussion>(d => d.ConversationId).OnDelete(DeleteBehavior.Cascade);

        // One for each report, also when two are opened at the same time.
        b.HasIndex(d => d.ReportId).IsUnique();
    }
}
