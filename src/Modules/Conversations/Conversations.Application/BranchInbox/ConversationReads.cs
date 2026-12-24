using BuildingBlocks.Pagination;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Conversations as they are returned, with the names of the student and of the authors.</summary>
internal sealed class ConversationReads(ConversationsDbContext db, IStudentDirectory students, IUserDirectory users)
{
    public async Task<ConversationDetails> DetailsAsync(Guid id, CancellationToken ct)
    {
        var row = await db.Conversations.AsNoTracking().Where(c => c.Id == id)
            .Join(db.InboxEntries, c => c.Id, e => e.ConversationId, (c, e) => new
            {
                c.StudentId,
                e.Kind,
                c.Title,
                e.Status,
                c.OpenedBy,
                c.OpenedAt,
                Messages = db.Messages.Where(m => m.ConversationId == c.Id).OrderBy(m => m.SentAt).ThenBy(m => m.Id)
                    .Select(m => new { m.Id, m.AuthorId, c.Participants.Single(p => p.Id == m.ParticipantId).Source, m.Text, m.SentAt }).ToList(),
            })
            .SingleAsync(ct);
        StudentSummary student = (await students.GetAsync([row.StudentId], ct)).Single();
        Dictionary<Guid, ConversationPerson> people = await PeopleAsync([row.OpenedBy, .. row.Messages.Select(m => m.AuthorId)], ct);
        return new ConversationDetails(
            id, row.Kind.ToString(), new ConversationStudent(student.Id, student.FullNameAr, student.FullNameEn), student.BranchId,
            row.Title, row.Status.ToString(), people[row.OpenedBy], row.OpenedAt,
            [.. row.Messages.Select(m => new ConversationMessageItem(m.Id, people[m.AuthorId], RoleOf(m.Source), m.Text, m.SentAt))]);
    }

    public async Task<ConversationMessageItem> MessageAsync(Message message, Participant author, CancellationToken ct) =>
        new(message.Id, (await PeopleAsync([message.AuthorId], ct))[message.AuthorId], RoleOf(author.Source), message.Text, message.SentAt);

    /// <summary>The conversations about these students that the people of <paramref name="source"/> take part in, the one
    /// written in last first.</summary>
    public async Task<PageResponse<ConversationItem>> PageAsync(string source, IReadOnlySet<Guid> studentIds, int page, int pageSize, CancellationToken ct)
    {
        (int p, int size) = PageResponse<ConversationItem>.Normalize(page, pageSize);
        Guid[] ids = [.. studentIds];
        IQueryable<Conversation> conversations = db.Conversations.AsNoTracking()
            .Where(c => ids.Contains(c.StudentId) && c.Participants.Any(x => x.Source == source));
        int total = await conversations.CountAsync(ct);
        if (!PageWindow.TrySkip(p, size, out int skip))
        {
            return PageResponse<ConversationItem>.Empty(p, size, total);
        }

        var rows = await conversations
            .Join(db.InboxEntries, c => c.Id, e => e.ConversationId,
                (c, e) => new { c.Id, e.Kind, c.StudentId, c.Title, e.Status, c.OpenedAt, c.LastMessageAt })
            .OrderByDescending(r => r.LastMessageAt).ThenByDescending(r => r.Id).Skip(skip).Take(size).ToListAsync(ct);
        var about = (await students.GetAsync(rows.Select(r => r.StudentId), ct))
            .ToDictionary(s => s.Id, s => new ConversationStudent(s.Id, s.FullNameAr, s.FullNameEn));
        return new PageResponse<ConversationItem>(
            [.. rows.Select(r => new ConversationItem(r.Id, r.Kind.ToString(), about[r.StudentId], r.Title, r.Status.ToString(), r.OpenedAt, r.LastMessageAt))],
            p, size, total);
    }

    private static string RoleOf(string source) => source == ParticipantSources.Supervisors ? "Supervisor" : "Guardian";

    private async Task<Dictionary<Guid, ConversationPerson>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await users.GetManyAsync(ids, ct)).ToDictionary(u => u.Id, u => new ConversationPerson(u.Id, u.FullName, u.FullNameEn));
}
