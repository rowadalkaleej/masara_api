using BuildingBlocks.Events;
using Conversations.Contracts;
using Conversations.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Reminds each Supervisor of the branch the student is in now, also on the main channel, unless the conversation was
/// answered or closed by then. The Head Supervisor is not reminded.</summary>
internal sealed class ConversationOverdueHandler(ConversationsDbContext db, IStudentDirectory students, IUserDirectory users, INotificationSender sender)
    : IIntegrationEventHandler<ConversationOverdue>
{
    public async Task HandleAsync(ConversationOverdue e, CancellationToken ct)
    {
        var overdue = await db.Conversations.AsNoTracking().Where(c => c.Id == e.ConversationId)
            .Join(db.InboxEntries, c => c.Id, i => i.ConversationId, (c, i) => new { c.StudentId, c.Title, i.IsOverdueTold })
            .SingleAsync(ct);
        if (!overdue.IsOverdueTold || (await students.GetAsync([overdue.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return;
        }

        // As with a message: the title is for the in-app text, and the text of the messages is never handed over.
        Dictionary<string, string> data = new()
        {
            ["studentAr"] = student.FullNameAr,
            ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
            ["title"] = overdue.Title,
        };
        await sender.SendAsync(await users.GetSupervisorsOfBranchAsync(student.BranchId, ct), NotificationTemplateKeys.ConversationOverdue, data,
            student.Id, $"/conversations/{e.ConversationId}", ct);
    }
}
