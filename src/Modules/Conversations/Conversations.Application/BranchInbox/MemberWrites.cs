using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

/// <summary>What the changes of the members of a conversation share. The handler saves.</summary>
internal sealed class MemberWrites(ConversationsDbContext db, ConversationAccess access, ConversationWrites writes, LiveWrites live)
{
    /// <summary>The conversation, for someone who may change its members.</summary>
    public async Task<Result<Conversation>> FindAsync(Guid id, CancellationToken ct) =>
        await access.FindAsync(id, ct) is not var (conversation, caller) ? ConversationsErrors.ConversationNotFound
        : CareTeamMember.MayBeManagedBy(caller) ? conversation
        : ConversationsErrors.MembersNotAllowed;

    /// <summary>The same, locked and with the members as the last change left them: two changes at the same time come one after
    /// the other.</summary>
    public async Task<Result<Conversation>> OpenAsync(Guid id, CancellationToken ct)
    {
        Result<Conversation> found = await FindAsync(id, ct);
        if (found.IsFailure)
        {
            return found;
        }

        await writes.LockAsync(found.Value!, ct);
        db.ChangeTracker.Clear();
        return await db.Conversations.Include(c => c.Participants).SingleAsync(c => c.Id == id, ct);
    }

    /// <param name="removed">The member who was just removed, if one was.</param>
    public void TellAfterCommit(Conversation conversation, Guid? removed = null)
    {
        LiveEvent told = new(LiveEventNames.MembersChanged, new LiveMembersChanged(conversation.Id));
        live.TellAfterCommit(conversation, _ => told, removed is { } userId ? new ToldOnLeaving(userId, told) : null);
    }
}
