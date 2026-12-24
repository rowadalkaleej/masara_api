using BuildingBlocks.Pagination;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Conversations as they are returned, with the names of the student and of the authors.</summary>
internal sealed class ConversationReads(ConversationsDbContext db, IStudentDirectory students, PeopleReads users)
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
            })
            .SingleAsync(ct);
        List<MessageRow> messages = await RowsAsync(db.Messages.Where(m => m.ConversationId == id), ct);
        StudentSummary student = (await students.GetAsync([row.StudentId], ct)).Single();
        Dictionary<Guid, ConversationPerson> people = await users.GetAsync([row.OpenedBy, .. messages.Select(m => m.AuthorId)], ct);
        return new ConversationDetails(
            id, row.Kind.ToString(), new ConversationStudent(student.Id, student.FullNameAr, student.FullNameEn), student.BranchId,
            row.Title, row.Status.ToString(), people[row.OpenedBy], row.OpenedAt,
            [.. messages.Select(m => Item(m, people))]);
    }

    public async Task<ConversationMessageItem> MessageAsync(Guid id, CancellationToken ct)
    {
        MessageRow row = (await RowsAsync(db.Messages.Where(m => m.Id == id), ct)).Single();
        return Item(row, await users.GetAsync([row.AuthorId], ct));
    }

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

    private static ConversationMessageItem Item(MessageRow row, Dictionary<Guid, ConversationPerson> people) => new(
        row.Id, people[row.AuthorId], RoleOf(row.Source), row.Text, row.SentAt, row.State.ToString(), row.EditedAt,
        [.. row.Files.Select(f => new ConversationAttachment(f.Id, f.FileName, f.ContentType, f.Kind.ToString(), f.Size))]);

    /// <summary>The messages, oldest first. The text and the files of a deleted or hidden one stay in the database.</summary>
    private Task<List<MessageRow>> RowsAsync(IQueryable<Message> messages, CancellationToken ct) =>
        messages.AsNoTracking()
            .Select(m => new { Message = m, IsGone = m.State == MessageState.Deleted || m.State == MessageState.Hidden })
            .OrderBy(x => x.Message.SentAt).ThenBy(x => x.Message.Id)
            .Select(x => new MessageRow(
                x.Message.Id,
                x.Message.AuthorId,
                db.Set<Participant>().Single(p => p.Id == x.Message.ParticipantId).Source,
                x.IsGone ? null : x.Message.Text,
                x.Message.SentAt,
                x.Message.State,
                x.IsGone ? null : x.Message.EditedAt,
                x.Message.Attachments.Where(a => !x.IsGone).OrderBy(a => a.Position)
                    .Select(a => new FileRow(a.Id, a.FileName, a.ContentType, a.Kind, a.Size)).ToList()))
            .ToListAsync(ct);

    private sealed record MessageRow(
        Guid Id, Guid AuthorId, string Source, string? Text, DateTimeOffset SentAt, MessageState State, DateTimeOffset? EditedAt, List<FileRow> Files);

    private sealed record FileRow(Guid Id, string FileName, string ContentType, AttachmentKind Kind, long Size);
}
