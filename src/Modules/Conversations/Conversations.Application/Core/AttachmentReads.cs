using BuildingBlocks.Files;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Core;

internal sealed class AttachmentReads(IEnumerable<IAttachmentSource> sources, IFileStorage storage)
{
    /// <summary>Opens a file of the conversation, or null when it has no such file or what it was on is gone.</summary>
    public async Task<AttachmentContent?> OpenAsync(Guid conversationId, Guid attachmentId, CancellationToken ct)
    {
        foreach (IAttachmentSource source in sources)
        {
            if (await source.FindAsync(conversationId, attachmentId, ct) is { } file)
            {
                return await storage.OpenReadAsync(file.StorageKey, ct) is { } opened
                    ? new AttachmentContent(opened.Content, opened.ContentType, file.FileName)
                    : null;
            }
        }

        return null;
    }
}

/// <summary>Knows files that whoever reads a conversation may open: those of its messages, and those of what is built on it.</summary>
internal interface IAttachmentSource
{
    /// <summary>Null when it has no such file in this conversation, or readers are not shown it any more.</summary>
    Task<FoundAttachment?> FindAsync(Guid conversationId, Guid attachmentId, CancellationToken ct);
}

internal sealed record FoundAttachment(string StorageKey, string FileName);

/// <summary>The files of the messages that were not deleted or hidden.</summary>
internal sealed class MessageAttachmentsSource(ConversationsDbContext db) : IAttachmentSource
{
    public Task<FoundAttachment?> FindAsync(Guid conversationId, Guid attachmentId, CancellationToken ct) =>
        db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.State != MessageState.Deleted && m.State != MessageState.Hidden)
            .SelectMany(m => m.Attachments)
            .Where(a => a.Id == attachmentId)
            .Select(a => new FoundAttachment(a.StorageKey, a.FileName))
            .SingleOrDefaultAsync(ct);
}
