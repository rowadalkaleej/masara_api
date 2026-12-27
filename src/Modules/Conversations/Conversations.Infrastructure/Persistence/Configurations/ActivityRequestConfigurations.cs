using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Conversations.Infrastructure.Persistence.Configurations;

/// <summary>The IEP and its objectives live in Iep: referenced by id, checked in code.</summary>
internal sealed class ActivityRequestConfiguration : IEntityTypeConfiguration<ActivityRequest>
{
    public void Configure(EntityTypeBuilder<ActivityRequest> b)
    {
        b.ToTable("activity_requests");
        b.HasKey(r => r.ConversationId);
        b.Property(r => r.ConversationId).ValueGeneratedNever();
        b.HasOne<Conversation>().WithOne().HasForeignKey<ActivityRequest>(r => r.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(r => r.Activities).WithOne().HasForeignKey(a => a.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(r => r.Activities).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasIndex(r => r.IepId);
    }
}

internal sealed class RequestedActivityConfiguration : IEntityTypeConfiguration<RequestedActivity>
{
    public void Configure(EntityTypeBuilder<RequestedActivity> b)
    {
        b.ToTable("requested_activities");
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).ValueGeneratedNever();
        b.Property(a => a.InstructionAr).HasMaxLength(ActivityRequest.InstructionMaxLength);
        b.Property(a => a.InstructionEn).HasMaxLength(ActivityRequest.InstructionMaxLength);
        b.Ignore(a => a.Done);
        b.HasMany(a => a.Marks).WithOne().HasForeignKey(m => m.ActivityId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(a => a.Marks).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasIndex(a => new { a.ConversationId, a.Position }).IsUnique();
    }
}

internal sealed class DoneMarkConfiguration : IEntityTypeConfiguration<DoneMark>
{
    public void Configure(EntityTypeBuilder<DoneMark> b)
    {
        b.ToTable("done_marks");
        b.HasKey(m => m.Id);
        b.Property(m => m.Id).ValueGeneratedNever();
        b.Property(m => m.Note).HasMaxLength(Message.TextMaxLength);
        b.Property(m => m.PhotoName).HasMaxLength(Attachment.FileNameMaxLength);
        b.Property(m => m.PhotoContentType).HasMaxLength(Attachment.ContentTypeMaxLength);
        b.Property(m => m.PhotoStorageKey).HasMaxLength(Attachment.StorageKeyMaxLength);

        // An activity has one mark at a time. The second index is for reading all there were.
        b.HasIndex(m => m.ActivityId, "IX_done_marks_standing").IsUnique().HasFilter("\"RemovedAt\" IS NULL");
        b.HasIndex(m => m.ActivityId);
    }
}
