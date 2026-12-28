using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Infrastructure.Persistence;

/// <summary>The Conversations module's DbContext, owning the <c>conversations</c> schema. The shared outbox and audit
/// tables are mapped but owned by <c>SharedDbContext</c>.</summary>
internal sealed class ConversationsDbContext(DbContextOptions<ConversationsDbContext> options) : DbContext(options)
{
    public const string Schema = "conversations";

    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<ConversationAuditEntry> AuditEntries => Set<ConversationAuditEntry>();
    public DbSet<ReadMark> ReadMarks => Set<ReadMark>();
    public DbSet<MessageRead> MessageReads => Set<MessageRead>();
    public DbSet<LastSeen> LastSeen => Set<LastSeen>();
    public DbSet<InboxEntry> InboxEntries => Set<InboxEntry>();
    public DbSet<ActivityRequest> ActivityRequests => Set<ActivityRequest>();
    public DbSet<ReportDiscussion> ReportDiscussions => Set<ReportDiscussion>();
    public DbSet<ReportRequestLink> ReportRequestLinks => Set<ReportRequestLink>();
    public DbSet<ReportRequestRead> ReportRequestReads => Set<ReportRequestRead>();
    public DbSet<ResponseTimeSetting> ResponseTime => Set<ResponseTimeSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ConversationsDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
