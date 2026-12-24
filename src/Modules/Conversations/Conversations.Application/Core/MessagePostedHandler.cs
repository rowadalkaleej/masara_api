using BuildingBlocks.Events;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.Core;

/// <summary>Tells the other participants about a message, each the way its row says. The people of the participant the
/// author wrote as are not told, the author included.</summary>
internal sealed class MessagePostedHandler(
    ConversationsDbContext db, IEnumerable<IParticipantSource> sources, IStudentDirectory students, INotificationSender sender)
    : IIntegrationEventHandler<MessagePosted>
{
    public async Task HandleAsync(MessagePosted e, CancellationToken ct)
    {
        Message message = await db.Messages.AsNoTracking().SingleAsync(m => m.Id == e.MessageId, ct);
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

        // Someone found in two participants takes part as the first (ConversationAccess), and is told as the first.
        HashSet<Guid> placed = [message.AuthorId];
        foreach (Participant participant in conversation.Participants.OrderBy(p => p.Position))
        {
            Guid[] users = [.. (await sources.Single(s => s.Key == participant.Source).GetUsersToTellAsync(student, ct)).Where(placed.Add)];
            if (participant.Id == message.ParticipantId)
            {
                continue;
            }

            await (participant.Notification == ParticipantNotification.InAppAndMainChannel
                ? sender.SendAsync(users, NotificationTemplateKeys.ConversationMessagePosted, data, student.Id, link, ct)
                : sender.SendInAppAsync(users, NotificationTemplateKeys.ConversationMessagePosted, data, student.Id, link, ct));
        }
    }
}
