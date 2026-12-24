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
    public async Task<ConversationDetails> DetailsAsync(Conversation conversation, CancellationToken ct)
    {
        InboxEntry entry = await db.InboxEntries.AsNoTracking().SingleAsync(e => e.ConversationId == conversation.Id, ct);
        List<Message> messages = await db.Messages.AsNoTracking().Where(m => m.ConversationId == conversation.Id)
            .OrderBy(m => m.SentAt).ThenBy(m => m.Id).ToListAsync(ct);
        StudentSummary student = (await students.GetAsync([conversation.StudentId], ct)).Single();
        Dictionary<Guid, ConversationPerson> people = await PeopleAsync([conversation.OpenedBy, .. messages.Select(m => m.AuthorId)], ct);
        return new ConversationDetails(
            conversation.Id, entry.Kind.ToString(), new ConversationStudent(student.Id, student.FullNameAr, student.FullNameEn), student.BranchId,
            conversation.Title, entry.Status.ToString(), people[conversation.OpenedBy], conversation.OpenedAt,
            [.. messages.Select(m => Item(m, conversation, people))]);
    }

    public async Task<ConversationMessageItem> MessageAsync(Conversation conversation, Message message, CancellationToken ct) =>
        Item(message, conversation, await PeopleAsync([message.AuthorId], ct));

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

    private static ConversationMessageItem Item(Message message, Conversation conversation, Dictionary<Guid, ConversationPerson> people) =>
        new(message.Id, people[message.AuthorId], RoleOf(conversation.Participants.Single(p => p.Id == message.ParticipantId)), message.Text, message.SentAt);

    private static string RoleOf(Participant author) => author.Source == ParticipantSources.Supervisors ? "Supervisor" : "Guardian";

    private async Task<Dictionary<Guid, ConversationPerson>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await users.GetManyAsync(ids, ct)).ToDictionary(u => u.Id, u => new ConversationPerson(u.Id, u.FullName, u.FullNameEn));
}
