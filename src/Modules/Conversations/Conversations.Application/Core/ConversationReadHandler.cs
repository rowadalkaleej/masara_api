using BuildingBlocks.Events;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;

namespace Conversations.Application.Core;

/// <summary>Whoever has read the conversation does not have to open their notifications of it as well: those about the messages up to
/// the one they were shown, whenever they were told of them, and the others they had by then. Nobody else's are marked.</summary>
internal sealed class ConversationReadHandler(ConversationsDbContext db, INotificationMarks marks) : IIntegrationEventHandler<ConversationRead>
{
    public async Task HandleAsync(ConversationRead e, CancellationToken ct)
    {
        IQueryable<Message> messages = db.Messages.AsNoTracking().Where(m => m.ConversationId == e.ConversationId);

        // None when the message is not of this conversation, which nobody checks for someone whose reading is not recorded.
        Guid[] read = await messages.Where(m => messages.Any(last => last.Id == e.MessageId
                && (m.SentAt < last.SentAt || m.SentAt == last.SentAt && m.Id.CompareTo(last.Id) <= 0)))
            .Select(m => m.Id).ToArrayAsync(ct);
        if (read.Length > 0 || e.MessageId is null)
        {
            await marks.MarkReadAsync(e.UserId, NotificationTemplateKeys.OfConversations, $"/conversations/{e.ConversationId}", read, e.OccurredAtUtc, ct);
        }
    }
}
