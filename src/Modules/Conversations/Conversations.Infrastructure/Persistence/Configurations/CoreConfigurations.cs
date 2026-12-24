using Conversations.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Conversations.Infrastructure.Persistence.Configurations;

/// <summary>Students live in Students and users in Identity: referenced by id, checked in code.</summary>
internal sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> b)
    {
        b.ToTable("conversations");
        b.HasKey(c => c.Id);
        b.Property(c => c.Title).HasMaxLength(Conversation.TitleMaxLength);
        b.HasMany(c => c.Participants).WithOne().HasForeignKey(p => p.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(c => c.Participants).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasIndex(c => new { c.StudentId, c.LastMessageAt });
    }
}

internal sealed class ParticipantConfiguration : IEntityTypeConfiguration<Participant>
{
    public void Configure(EntityTypeBuilder<Participant> b)
    {
        b.ToTable("participants");
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.Property(p => p.Source).HasMaxLength(Participant.SourceMaxLength);
        b.Property(p => p.Permission).HasConversion<short>();
        b.Property(p => p.Notification).HasConversion<short>();
        b.Property(p => p.Moderation).HasConversion<short>();
        b.HasIndex(p => new { p.ConversationId, p.Position }).IsUnique();
    }
}

internal sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> b)
    {
        b.ToTable("messages");
        b.HasKey(m => m.Id);
        b.Property(m => m.Text).HasMaxLength(Message.TextMaxLength);
        b.HasOne<Conversation>().WithMany().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Participant>().WithMany().HasForeignKey(m => m.ParticipantId).OnDelete(DeleteBehavior.Restrict);
        b.Property(m => m.State).HasConversion<short>();
        b.HasMany(m => m.Attachments).WithOne().HasForeignKey(a => a.MessageId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(m => m.Attachments).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasIndex(m => new { m.ConversationId, m.SentAt });
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> b)
    {
        b.ToTable("attachments");
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).ValueGeneratedNever();
        b.Property(a => a.FileName).HasMaxLength(Attachment.FileNameMaxLength);
        b.Property(a => a.ContentType).HasMaxLength(Attachment.ContentTypeMaxLength);
        b.Property(a => a.Kind).HasConversion<short>();
        b.Property(a => a.StorageKey).HasMaxLength(Attachment.StorageKeyMaxLength);
        b.HasIndex(a => new { a.MessageId, a.Position }).IsUnique();
    }
}

/// <summary>Restricted, not cascading: what has an audit is not erased by erasing its conversation or message.</summary>
internal sealed class ConversationAuditEntryConfiguration : IEntityTypeConfiguration<ConversationAuditEntry>
{
    public void Configure(EntityTypeBuilder<ConversationAuditEntry> b)
    {
        b.ToTable("audit_entries");
        b.HasKey(e => e.Id);
        b.Property(e => e.Action).HasConversion<short>();
        b.Property(e => e.OldText).HasMaxLength(Message.TextMaxLength);
        b.Property(e => e.NewText).HasMaxLength(Message.TextMaxLength);
        b.Property(e => e.Reason).HasMaxLength(ConversationAuditEntry.ReasonMaxLength);
        b.HasOne<Conversation>().WithMany().HasForeignKey(e => e.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Message>().WithMany().HasForeignKey(e => e.MessageId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.ConversationId, e.At });
    }
}
