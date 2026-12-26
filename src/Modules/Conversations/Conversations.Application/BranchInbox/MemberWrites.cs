using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

/// <summary>What the changes of the members of a conversation share. The handler saves.</summary>
internal sealed class MemberWrites(ConversationAccess access, LiveWrites live)
{
    /// <summary>The conversation, for someone who may change its members.</summary>
    public async Task<Result<Conversation>> FindAsync(Guid id, CancellationToken ct) => ForManager(await access.FindToChangeAsync(id, ct));

    /// <summary>The same, opened for the change.</summary>
    public async Task<Result<Conversation>> OpenAsync(Guid id, CancellationToken ct) => ForManager(await access.OpenAsync(id, ct));

    /// <param name="removed">The member who was just removed, if one was.</param>
    public void TellAfterCommit(Conversation conversation, Guid? removed = null)
    {
        LiveEvent told = new(LiveEventNames.MembersChanged, new LiveMembersChanged(conversation.Id));
        live.TellAfterCommit(conversation, _ => told, removed is { } userId ? new ToldOnLeaving(userId, told) : null);
    }

    private static Result<Conversation> ForManager(Result<(Conversation Conversation, Participant Caller)> found) =>
        found.IsFailure ? found.Error
        : CareTeamMember.MayBeManagedBy(found.Value.Caller) ? found.Value.Conversation
        : ConversationsErrors.MembersNotAllowed;
}
