using BuildingBlocks.Events;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Core;

/// <summary>Tells the other participants about a message (see <see cref="ToldWrites"/>), unless it was deleted or hidden by then.</summary>
internal sealed class MessagePostedHandler(ConversationsDbContext db, ToldWrites told, IEnumerable<IAfterMessageTold> afterTold) : IIntegrationEventHandler<MessagePosted>
{
    public async Task HandleAsync(MessagePosted e, CancellationToken ct)
    {
        Message message = await db.Messages.AsNoTracking().SingleAsync(m => m.Id == e.MessageId, ct);
        if (message.IsGone)
        {
            return;
        }

        Conversation conversation = await db.Conversations.AsNoTracking().Include(c => c.Participants).SingleAsync(c => c.Id == e.ConversationId, ct);
        if (!await told.TellAsync(conversation, new Told(message.ParticipantId, message.AuthorId, message.SentAt, message.Id), ct))
        {
            return;
        }

        foreach (IAfterMessageTold after in afterTold)
        {
            await after.HandleAsync(message, conversation.Participants.Single(p => p.Id == message.ParticipantId), ct);
        }
    }
}
