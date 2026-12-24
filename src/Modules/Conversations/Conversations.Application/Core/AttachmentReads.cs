using BuildingBlocks.Files;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Core;

internal sealed class AttachmentReads(ConversationsDbContext db, IFileStorage storage)
{
    /// <summary>Opens a file of the conversation, or null when it has no such file or its message was deleted or
    /// hidden.</summary>
    public async Task<AttachmentContent?> OpenAsync(Guid conversationId, Guid attachmentId, CancellationToken ct)
    {
        var file = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.State != MessageState.Deleted && m.State != MessageState.Hidden)
            .SelectMany(m => m.Attachments)
            .Where(a => a.Id == attachmentId)
            .Select(a => new { a.StorageKey, a.FileName })
            .SingleOrDefaultAsync(ct);
        return file is not null && await storage.OpenReadAsync(file.StorageKey, ct) is { } opened
            ? new AttachmentContent(opened.Content, opened.ContentType, file.FileName)
            : null;
    }
}
