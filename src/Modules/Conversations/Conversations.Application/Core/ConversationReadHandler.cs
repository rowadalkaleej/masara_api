using BuildingBlocks.Events;
using Conversations.Contracts;
using Notifications.Contracts;

namespace Conversations.Application.Core;

/// <summary>Whoever has read the conversation does not have to open their notifications of it as well. Nobody else's are
/// marked.</summary>
internal sealed class ConversationReadHandler(INotificationMarks marks) : IIntegrationEventHandler<ConversationRead>
{
    public Task HandleAsync(ConversationRead e, CancellationToken ct) =>
        marks.MarkReadAsync(e.UserId, NotificationTemplateKeys.OfConversations, $"/conversations/{e.ConversationId}", ct);
}
