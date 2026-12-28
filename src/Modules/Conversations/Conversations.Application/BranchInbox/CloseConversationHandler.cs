using BuildingBlocks.Messaging;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

internal sealed class CloseConversationHandler(ConversationsDbContext db, ConversationAccess access, BranchInboxWrites inbox, TimeProvider clock)
    : ICommandHandler<CloseConversationCommand>
{
    public async Task<Result> HandleAsync(CloseConversationCommand command, CancellationToken ct = default)
    {
        Result<(Conversation, Participant)> opened = await access.OpenAsync(command.ConversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        (Conversation conversation, Participant caller) = opened.Value;
        if (!InboxEntry.MayBeClosedBy(caller))
        {
            return ConversationsErrors.ClosingNotAllowed;
        }

        Result allowed = await access.MayChangeAsync(conversation, ct);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        await inbox.ChangeLockedAsync(conversation, entry => entry.Close(clock.GetUtcNow()), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
