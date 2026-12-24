using BuildingBlocks.Events;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.Core;

/// <summary>Tells the other participants about a message, each the way its row says. The participant the author wrote as
/// is not told; someone in it who is also found in another is told as the other. The author is never told.
/// Nobody is told about a message deleted or hidden by then.</summary>
internal sealed class MessagePostedHandler(
    ConversationsDbContext db, ConversationAccess access, IStudentDirectory students, INotificationSender sender)
    : IIntegrationEventHandler<MessagePosted>
{
    public async Task HandleAsync(MessagePosted e, CancellationToken ct)
    {
        Message message = await db.Messages.AsNoTracking().SingleAsync(m => m.Id == e.MessageId, ct);
        if (message.IsGone)
        {
            return;
        }

        Conversation conversation = await db.Conversations.AsNoTracking().Include(c => c.Participants).SingleAsync(c => c.Id == e.ConversationId, ct);
        if ((await students.GetAsync([conversation.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return;
        }

        // The title is for the in-app text; the text of the message is never handed over.
        Dictionary<string, string> data = new()
        {
            ["studentAr"] = student.FullNameAr,
            ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
            ["title"] = conversation.Title,
        };
        string link = $"/conversations/{conversation.Id}";

        // Left out before people are placed, so that it does not keep anyone from being told as another participant.
        IEnumerable<Participant> others = conversation.Participants.Where(p => p.Id != message.ParticipantId);
        await foreach ((Participant participant, IReadOnlyList<Guid> found) in access.PlaceAsync(others, source => source.GetUsersToTellAsync(student, ct)))
        {
            Guid[] users = [.. found.Where(u => u != message.AuthorId)];
            await (participant.Notification == ParticipantNotification.InAppAndMainChannel
                ? sender.SendAsync(users, NotificationTemplateKeys.ConversationMessagePosted, data, student.Id, link, ct)
                : sender.SendInAppAsync(users, NotificationTemplateKeys.ConversationMessagePosted, data, student.Id, link, ct));
        }
    }
}
