using BuildingBlocks.Events;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Tells a care team member, in the app only, that they were added to a conversation, unless they were removed or lost
/// their access by then, or the conversation was hidden.</summary>
internal sealed class MemberAddedHandler(ConversationsDbContext db, CareTeamReads careTeam, IStudentDirectory students, INotificationSender sender)
    : IIntegrationEventHandler<ConversationMemberAdded>
{
    public async Task HandleAsync(ConversationMemberAdded e, CancellationToken ct)
    {
        Conversation conversation = await db.Conversations.AsNoTracking().Include(c => c.Participants).SingleAsync(c => c.Id == e.ConversationId, ct);
        if (conversation.IsHidden || conversation.TakingPart().SingleOrDefault(p => p.Id == e.ParticipantId) is not { UserId: { } userId }
            || (await students.GetAsync([conversation.StudentId], ct)).SingleOrDefault() is not { } student
            || !(await careTeam.OfAsync(student, ct)).Contains(userId))
        {
            return;
        }

        Dictionary<string, string> data = new()
        {
            ["studentAr"] = student.FullNameAr,
            ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
            ["title"] = conversation.Title,
        };
        await sender.SendInAppAsync([userId], NotificationTemplateKeys.ConversationMemberAdded, data, student.Id, $"/conversations/{conversation.Id}", ct: ct);
    }
}
