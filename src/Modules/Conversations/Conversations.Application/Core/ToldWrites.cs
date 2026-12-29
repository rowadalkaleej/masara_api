using Conversations.Domain.Core;
using Conversations.Infrastructure;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.Core;

/// <summary>A message, or what counts as one, that the others are told of.</summary>
/// <param name="ParticipantId">Whom the author wrote as.</param>
/// <param name="SubjectId">What the notifications are about (see <see cref="INotificationMarks"/>); null for the whole conversation.</param>
/// <param name="TemplateKey">One of <see cref="NotificationTemplateKeys.OfConversations"/>.</param>
/// <param name="EveryGuardianBut">For what every guardian is to be told, the author too when they are one: those who know of it already, who are not told. Null for
/// a message.</param>
internal sealed record Told(
    Guid ParticipantId, Guid AuthorId, DateTimeOffset At, Guid? SubjectId, string TemplateKey = NotificationTemplateKeys.ConversationMessagePosted,
    IReadOnlyCollection<Guid>? EveryGuardianBut = null);

/// <summary>Tells the other participants, each the way its row says. The participant the author wrote as is not told; someone in it who is also found in
/// another is told as the other. While the Guardian portal is closed, a guardian who takes part as staff too is told as staff. Those who are told of replies only (see <see cref="IParticipantSource.GetUsersToTellOfRepliesAsync"/>) are told whoever wrote it.
/// The author is not told, but as a guardian by <see cref="Told.EveryGuardianBut"/>, and nobody is in a conversation hidden by then.</summary>
internal sealed class ToldWrites(
    ConversationsDbContext db, ConversationAccess access, IStudentDirectory students, IEnumerable<IParticipantSource> sources, PortalReads portal,
    INotificationSender sender, IEnumerable<ICountsAsMessage> counting)
{
    /// <returns>False when there was nobody to ask about: the conversation is hidden, or its student is gone.</returns>
    public async Task<bool> TellAsync(Conversation conversation, Told message, CancellationToken ct)
    {
        if (conversation.IsHidden || (await students.GetAsync([conversation.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return false;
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
        List<Guid> wroteBefore =
        [
            conversation.OpenedBy,
            .. await db.Messages.Where(m => m.ConversationId == conversation.Id && m.SentAt < message.At).Select(m => m.AuthorId).Distinct().ToArrayAsync(ct),
        ];
        foreach (ICountsAsMessage other in counting)
        {
            wroteBefore.AddRange(await other.GetAuthorsAsync(conversation.Id, message.At, ct));
        }

        HashSet<Guid> told = [.. message.EveryGuardianBut ?? []];

        // Left out before people are placed, so that it does not keep anyone from being told as another participant.
        // So is who was added only after the message.
        IEnumerable<Participant> others = conversation.TakingPart()
            .Where(p => p.Id != message.ParticipantId && (p.AddedAt is null || p.AddedAt <= message.At));
        if (await portal.IsClosedAsync(ct))
        {
            // The first one that somebody is found in counts, so the guardians come last.
            others = others.OrderBy(AreGuardians);
        }

        await foreach ((Participant participant, IReadOnlyList<Guid> found) in access.PlaceAsync(others,
            async source => [.. await source.GetUsersToTellAsync(student, ct), .. await FollowersAsync(source)]))
        {
            await SendAsync(participant, found);
        }

        if (conversation.TakingPart().SingleOrDefault(p => p.Id == message.ParticipantId) is { } authors)
        {
            await SendAsync(authors, authors.People().Among([.. await FollowersAsync(sources.Single(s => s.Key == authors.Source))]));
        }

        return true;

        bool AreGuardians(Participant participant) => sources.Single(s => s.Key == participant.Source).AreGuardians;

        async Task<IEnumerable<Guid>> FollowersAsync(IParticipantSource source) => (await source.GetUsersToTellOfRepliesAsync(ct)).Intersect(wroteBefore);

        async Task SendAsync(Participant participant, IEnumerable<Guid> found)
        {
            bool asGuardians = AreGuardians(participant);
            Guid[] users = [.. found.Where(u => (u != message.AuthorId || asGuardians && message.EveryGuardianBut is not null) && told.Add(u))];
            await (participant.Notification == ParticipantNotification.InAppAndMainChannel
                ? sender.SendAsync(users, message.TemplateKey, data, student.Id, link, message.SubjectId, asGuardians, ct)
                : sender.SendInAppAsync(users, message.TemplateKey, data, student.Id, link, message.SubjectId, asGuardians, ct));
        }
    }
}
