using BuildingBlocks.Events;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Reminds the Supervisors who are told about a message too (see <see cref="SupervisorsSource"/>), also on the main
/// channel, unless the conversation was answered or closed by then, or hidden.</summary>
internal sealed class ConversationOverdueHandler(
    ConversationsDbContext db, IStudentDirectory students, IEnumerable<IParticipantSource> sources, INotificationSender sender)
    : IIntegrationEventHandler<ConversationOverdue>
{
    public async Task HandleAsync(ConversationOverdue e, CancellationToken ct)
    {
        var overdue = await db.Conversations.AsNoTracking().Where(c => c.Id == e.ConversationId)
            .Join(db.InboxEntries, c => c.Id, i => i.ConversationId, (c, i) => new { c.StudentId, c.Title, i.IsOverdueTold, IsHidden = c.HiddenAt != null })
            .SingleAsync(ct);
        if (overdue.IsHidden || !overdue.IsOverdueTold || (await students.GetAsync([overdue.StudentId], ct)).SingleOrDefault() is not { } student)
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
        IParticipantSource supervisors = sources.Single(s => s.Key == ParticipantSources.Supervisors);
        await sender.SendAsync(await supervisors.GetUsersToTellAsync(student, ct), NotificationTemplateKeys.ConversationOverdue, data,
            student.Id, $"/conversations/{e.ConversationId}", ct: ct);
    }
}
