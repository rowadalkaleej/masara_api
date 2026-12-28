using BuildingBlocks.Events;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.Core;

/// <summary>Tells the other participants about a message, each the way its row says. The participant the author wrote as
/// is not told; someone in it who is also found in another is told as the other. While the Guardian portal is closed, a guardian who takes part as staff too is
/// told as staff. Those who are told of replies only
/// (see <see cref="IParticipantSource.GetUsersToTellOfRepliesAsync"/>) are told whoever wrote it. The author is never told.
/// Nobody is told about a message deleted or hidden by then, nor about any in a conversation hidden by then.</summary>
internal sealed class MessagePostedHandler(
    ConversationsDbContext db, ConversationAccess access, IStudentDirectory students, IEnumerable<IParticipantSource> sources, PortalReads portal,
    INotificationSender sender, IEnumerable<IAfterMessageTold> afterTold)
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
        if (conversation.IsHidden || (await students.GetAsync([conversation.StudentId], ct)).SingleOrDefault() is not { } student)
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

        // Whoever opened it follows it too: a kind can be opened without a message.
        Guid[] wroteBefore =
        [
            conversation.OpenedBy,
            .. await db.Messages.Where(m => m.ConversationId == conversation.Id && m.SentAt < message.SentAt).Select(m => m.AuthorId).Distinct().ToArrayAsync(ct),
        ];
        HashSet<Guid> told = [message.AuthorId];

        // Left out before people are placed, so that it does not keep anyone from being told as another participant.
        // So is who was added only after the message.
        IEnumerable<Participant> others = conversation.TakingPart()
            .Where(p => p.Id != message.ParticipantId && (p.AddedAt is null || p.AddedAt <= message.SentAt));
        if (await portal.IsClosedAsync(ct))
        {
            // The first one that somebody is found in counts, so the guardians come last.
            others = others.OrderBy(AreGuardians);
        }

        await foreach ((Participant participant, IReadOnlyList<Guid> found) in access.PlaceAsync(others,
            async source => [.. await source.GetUsersToTellAsync(student, ct), .. await FollowersAsync(source)]))
        {
            await TellAsync(participant, found);
        }

        if (conversation.TakingPart().SingleOrDefault(p => p.Id == message.ParticipantId) is { } authors)
        {
            await TellAsync(authors, authors.People().Among([.. await FollowersAsync(sources.Single(s => s.Key == authors.Source))]));
        }

        foreach (IAfterMessageTold after in afterTold)
        {
            await after.HandleAsync(message, conversation.Participants.Single(p => p.Id == message.ParticipantId), ct);
        }

        bool AreGuardians(Participant participant) => sources.Single(s => s.Key == participant.Source).AreGuardians;

        async Task<IEnumerable<Guid>> FollowersAsync(IParticipantSource source) => (await source.GetUsersToTellOfRepliesAsync(ct)).Intersect(wroteBefore);

        async Task TellAsync(Participant participant, IEnumerable<Guid> found)
        {
            Guid[] users = [.. found.Where(told.Add)];
            bool asGuardians = AreGuardians(participant);
            await (participant.Notification == ParticipantNotification.InAppAndMainChannel
                ? sender.SendAsync(users, NotificationTemplateKeys.ConversationMessagePosted, data, student.Id, link, message.Id, asGuardians, ct)
                : sender.SendInAppAsync(users, NotificationTemplateKeys.ConversationMessagePosted, data, student.Id, link, message.Id, asGuardians, ct));
        }
    }
}
