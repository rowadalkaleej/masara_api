using Conversations.Contracts;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Core;

internal sealed class AuditReads(ConversationsDbContext db, PeopleReads people)
{
    /// <summary>The audit of the conversation, oldest first.</summary>
    public async Task<ConversationAuditItem[]> EntriesAsync(Guid conversationId, CancellationToken ct)
    {
        var rows = await db.AuditEntries.AsNoTracking().Where(e => e.ConversationId == conversationId)
            .OrderBy(e => e.At).ThenBy(e => e.Id)
            .Select(e => new { e.Id, e.MessageId, e.Action, e.UserId, e.At, e.OldText, e.NewText, e.FileNames, e.Reason })
            .ToListAsync(ct);
        Dictionary<Guid, ConversationPerson> by = await people.GetAsync(rows.Select(r => r.UserId).Distinct(), ct);
        return [.. rows.Select(r => new ConversationAuditItem(r.Id, r.MessageId, r.Action.ToString(), by[r.UserId], r.At, r.OldText, r.NewText, r.FileNames, r.Reason))];
    }
}
