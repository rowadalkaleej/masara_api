using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Core;

/// <summary>Messages as they are returned to someone who takes part as the given participant, with the names of their authors
/// and, for a participant that sees it, of those who read them.</summary>
internal sealed class MessageReads(ConversationsDbContext db, PeopleReads people, IEnumerable<IParticipantSource> sources)
{
    /// <summary>The messages of the conversation, oldest first.</summary>
    public Task<ConversationMessageItem[]> InConversationAsync(Guid conversationId, Participant caller, CancellationToken ct) =>
        ItemsAsync(db.Messages.Where(m => m.ConversationId == conversationId), caller, ct);

    public async Task<ConversationMessageItem> OneAsync(Guid id, Participant caller, CancellationToken ct) =>
        (await ItemsAsync(db.Messages.Where(m => m.Id == id), caller, ct)).Single();

    /// <summary>The text and the files of a deleted or hidden message stay in the database.</summary>
    private async Task<ConversationMessageItem[]> ItemsAsync(IQueryable<Message> messages, Participant caller, CancellationToken ct)
    {
        var rows = await messages.AsNoTracking()
            .Select(m => new { Message = m, IsGone = m.State == MessageState.Deleted || m.State == MessageState.Hidden })
            .OrderBy(x => x.Message.SentAt).ThenBy(x => x.Message.Id)
            .Select(x => new
            {
                x.Message.Id,
                x.Message.AuthorId,
                x.Message.ParticipantId,
                db.Set<Participant>().Single(p => p.Id == x.Message.ParticipantId).Source,
                Text = x.IsGone ? null : x.Message.Text,
                x.Message.SentAt,
                x.Message.State,
                EditedAt = x.IsGone ? null : x.Message.EditedAt,
                Files = x.Message.Attachments.Where(a => !x.IsGone).OrderBy(a => a.Position)
                    .Select(a => new { a.Id, a.FileName, a.ContentType, a.Kind, a.Size }).ToList(),
            })
            .ToListAsync(ct);
        List<MessageRead> reads = caller.Visibility.HasFlag(ParticipantVisibility.SeesReading)
            ? await messages.Where(m => m.ParticipantId == caller.Id).Join(db.MessageReads.AsNoTracking(), m => m.Id, r => r.MessageId, (_, r) => r)
                .OrderBy(r => r.ReadAt).ThenBy(r => r.UserId).ToListAsync(ct)
            : [];
        Dictionary<Guid, ConversationPerson> named = await people.GetAsync(rows.Select(r => r.AuthorId).Concat(reads.Select(r => r.UserId)).Distinct(), ct);
        ILookup<Guid, ConversationReader> readers = reads.ToLookup(r => r.MessageId, r =>
        {
            ConversationPerson? reader = named.GetValueOrDefault(r.UserId);
            return new ConversationReader(r.UserId, reader?.FullName, reader?.FullNameEn, r.ReadAt);
        });
        var roles = sources.ToDictionary(s => s.Key, s => s.AuthorRole);
        return [.. rows.Select(r => new ConversationMessageItem(
            r.Id, named.GetValueOrDefault(r.AuthorId), roles[r.Source], r.Text, r.SentAt, r.State.ToString(), r.EditedAt,
            [.. r.Files.Select(f => new ConversationAttachment(f.Id, f.FileName, f.ContentType, f.Kind.ToString(), f.Size))],
            caller.Visibility.HasFlag(ParticipantVisibility.SeesReading) && r.ParticipantId == caller.Id ? [.. readers[r.Id]] : null))];
    }
}
