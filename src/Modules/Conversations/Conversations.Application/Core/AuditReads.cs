using Conversations.Contracts;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Conversations.Application.Core;

internal sealed class AuditReads(ConversationsDbContext db, PeopleReads people, IStudentDirectory students)
{
    /// <summary>The audit of the conversation, oldest first.</summary>
    public async Task<ConversationAuditItem[]> EntriesAsync(Guid conversationId, CancellationToken ct)
    {
        var rows = await db.AuditEntries.AsNoTracking().Where(e => e.ConversationId == conversationId)
            .OrderBy(e => e.At).ThenBy(e => e.Id)
            .Select(e => new { e.Id, e.MessageId, e.Action, e.UserId, e.At, e.OldText, e.NewText, e.FileNames, e.Reason, e.FromStudentId, e.ToStudentId, e.ReportId, e.ReportFirstDay, e.ReportLastDay })
            .ToListAsync(ct);
        Dictionary<Guid, ConversationPerson> by = await people.GetAsync(rows.Select(r => r.UserId).Distinct(), ct);
        var moved = (await students.GetAsync(rows.SelectMany(r => new[] { r.FromStudentId, r.ToStudentId }).OfType<Guid>(), ct)).ToDictionary(s => s.Id);
        return
        [
            .. rows.Select(r => new ConversationAuditItem(r.Id, r.MessageId, r.Action.ToString(), by.GetValueOrDefault(r.UserId), r.At, r.OldText, r.NewText, r.FileNames, r.Reason,
                Student(r.FromStudentId), Student(r.ToStudentId),
                r is { ReportId: { } report, ReportFirstDay: { } first, ReportLastDay: { } last } ? new ConversationAuditReport(report, first, last) : null)),
        ];

        ConversationStudent? Student(Guid? id) =>
            id is { } student && moved.TryGetValue(student, out StudentSummary? found)
                ? new ConversationStudent(found.Id, found.FullNameAr, found.FullNameEn)
                : null;
    }
}
