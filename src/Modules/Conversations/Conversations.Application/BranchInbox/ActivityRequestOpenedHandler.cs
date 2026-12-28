using BuildingBlocks.Events;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Tells the guardians with access of a new activity request, in the app and once on the main channel, unless it was hidden by then. It is
/// the only thing they are ever told of its activities: there is no reminder. Whoever opened it is not told.</summary>
internal sealed class ActivityRequestOpenedHandler(
    ConversationsDbContext db, IStudentDirectory students, IEnumerable<IParticipantSource> sources, INotificationSender sender)
    : IIntegrationEventHandler<ActivityRequestOpened>
{
    public async Task HandleAsync(ActivityRequestOpened e, CancellationToken ct)
    {
        Conversation conversation = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == e.ConversationId, ct);
        if (conversation.IsHidden || (await students.GetAsync([conversation.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return;
        }

        IReadOnlyCollection<Guid> guardians = await sources.Single(s => s.Key == ParticipantSources.Guardians).GetUsersToTellAsync(student, ct);
        Dictionary<string, string> data = new()
        {
            ["studentAr"] = student.FullNameAr,
            ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
            ["title"] = conversation.Title,
        };
        await sender.SendAsync(
            [.. guardians.Where(g => g != conversation.OpenedBy)], NotificationTemplateKeys.ConversationActivityRequest, data, student.Id,
            $"/conversations/{conversation.Id}", asGuardians: true, ct: ct);
    }
}
