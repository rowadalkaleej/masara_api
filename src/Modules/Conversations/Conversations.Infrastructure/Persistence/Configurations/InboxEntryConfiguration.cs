using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Conversations.Infrastructure.Persistence.Configurations;

internal sealed class InboxEntryConfiguration : IEntityTypeConfiguration<InboxEntry>
{
    public void Configure(EntityTypeBuilder<InboxEntry> b)
    {
        b.ToTable("inbox_entries");
        b.HasKey(e => e.ConversationId);
        b.Property(e => e.Kind).HasConversion<short>();
        b.Property(e => e.Status).HasConversion<short>();
        b.HasIndex(e => new { e.Status, e.WaitingSince });
        b.HasOne<Conversation>().WithOne().HasForeignKey<InboxEntry>(e => e.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}
