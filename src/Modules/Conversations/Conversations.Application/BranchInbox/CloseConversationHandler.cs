using BuildingBlocks.Messaging;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Infrastructure.Persistence;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

internal sealed class CloseConversationHandler(ConversationsDbContext db, ConversationAccess access, InboxWrites inbox) : ICommandHandler<CloseConversationCommand>
{
    public async Task<Result> HandleAsync(CloseConversationCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.ConversationId, ct) is not var (conversation, caller))
        {
            return ConversationsErrors.ConversationNotFound;
        }

        if (caller.Source != ParticipantSources.Supervisors)
        {
            return ConversationsErrors.ClosingNotAllowed;
        }

        await inbox.ChangeAsync(conversation, entry => entry.Close(), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
