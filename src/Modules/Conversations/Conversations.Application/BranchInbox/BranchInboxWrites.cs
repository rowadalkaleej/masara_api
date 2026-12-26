using BuildingBlocks.Outbox;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.BranchInbox;

/// <summary>Changes what the branch inbox knows of a conversation, and tells the live connections when that changes its
/// status. Says so too when nothing waits for the Supervisors any more. The handler saves.</summary>
internal sealed class BranchInboxWrites(ConversationsDbContext db, ConversationAccess access, LiveWrites live, TimeProvider clock)
{
    /// <summary>A change that nobody asked for, by the conversation as it is now: it comes after a message that is being written.
    /// Does nothing to a hidden conversation, which changes no more.</summary>
    public async Task ChangeAsync(Conversation conversation, Action<InboxEntry> change, CancellationToken ct)
    {
        await access.LockAsync(conversation.Id, ct);
        await db.Entry(conversation).ReloadAsync(ct);
        if (!conversation.IsHidden)
        {
            await ChangeLockedAsync(conversation, change, ct);
        }
    }

    /// <summary>For a command that has opened the conversation: the entry is read here, as the last change left it.</summary>
    public async Task ChangeLockedAsync(Conversation conversation, Action<InboxEntry> change, CancellationToken ct)
    {
        InboxEntry entry = await db.InboxEntries.SingleAsync(e => e.ConversationId == conversation.Id, ct);
        (ConversationStatus before, DateTimeOffset since) = (entry.Status, entry.WaitingSince);
        change(entry);
        if (entry.Status != before)
        {
            live.TellAfterCommit(conversation, LiveEventNames.StatusChanged,
                new LiveStatusChanged(conversation.Id, entry.Status.ToString(), conversation.LastMessageAt));
        }

        // Also a second reply, and closing after a reply: a care team member may have written in between.
        if (entry.Status != ConversationStatus.WaitingForSupervisor && (entry.Status != before || entry.WaitingSince != since))
        {
            Answered(conversation);
        }
    }

    /// <summary>For a change that is not made here and leaves the Supervisors nothing to answer.</summary>
    public void Answered(Conversation conversation) =>
        db.Outbox().Enqueue(new ConversationAnswered(Guid.CreateVersion7(), clock.GetUtcNow(), conversation.Id));
}
