using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Core;

/// <summary>Messages as they are returned, with the names of their authors.</summary>
internal sealed class MessageReads(ConversationsDbContext db, PeopleReads people, IEnumerable<IParticipantSource> sources)
{
    /// <summary>The messages of the conversation, oldest first.</summary>
    public Task<ConversationMessageItem[]> InConversationAsync(Guid conversationId, CancellationToken ct) =>
        ItemsAsync(db.Messages.Where(m => m.ConversationId == conversationId), ct);

    public async Task<ConversationMessageItem> OneAsync(Guid id, CancellationToken ct) =>
        (await ItemsAsync(db.Messages.Where(m => m.Id == id), ct)).Single();

    /// <summary>The text and the files of a deleted or hidden message stay in the database.</summary>
    private async Task<ConversationMessageItem[]> ItemsAsync(IQueryable<Message> messages, CancellationToken ct)
    {
        var rows = await messages.AsNoTracking()
            .Select(m => new { Message = m, IsGone = m.State == MessageState.Deleted || m.State == MessageState.Hidden })
            .OrderBy(x => x.Message.SentAt).ThenBy(x => x.Message.Id)
            .Select(x => new
            {
                x.Message.Id,
                x.Message.AuthorId,
                db.Set<Participant>().Single(p => p.Id == x.Message.ParticipantId).Source,
                Text = x.IsGone ? null : x.Message.Text,
                x.Message.SentAt,
                x.Message.State,
                EditedAt = x.IsGone ? null : x.Message.EditedAt,
                Files = x.Message.Attachments.Where(a => !x.IsGone).OrderBy(a => a.Position)
                    .Select(a => new { a.Id, a.FileName, a.ContentType, a.Kind, a.Size }).ToList(),
            })
            .ToListAsync(ct);
        Dictionary<Guid, ConversationPerson> authors = await people.GetAsync(rows.Select(r => r.AuthorId).Distinct(), ct);
        var roles = sources.ToDictionary(s => s.Key, s => s.AuthorRole);
        return [.. rows.Select(r => new ConversationMessageItem(
            r.Id, authors[r.AuthorId], roles[r.Source], r.Text, r.SentAt, r.State.ToString(), r.EditedAt,
            [.. r.Files.Select(f => new ConversationAttachment(f.Id, f.FileName, f.ContentType, f.Kind.ToString(), f.Size))]))];
    }
}
