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
        b.HasIndex(m => new { m.ConversationId, m.SentAt });
    }
}
