using BuildingBlocks;
using BuildingBlocks.Outbox;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>What the signed-in user does to conversations: adds messages, which the other participants are told about once
/// saved, and edits, deletes and hides them, which nobody is told about and which leaves an audit entry each. The
/// handler saves, with <see cref="SaveAsync"/>.</summary>
internal sealed class ConversationWrites(ConversationsDbContext db, AttachmentWrites attachments, ICurrentUser currentUser, TimeProvider clock)
{
    private Guid Me => currentUser.UserId ?? Guid.Empty;

    /// <summary>A message in a conversation that others may be writing in at the same time: they come one after the
    /// other, so whatever is worked out from the last message is right.</summary>
    public Task<Result<Message>> WriteInOpenAsync(
        Conversation conversation, Participant author, string text, IReadOnlyList<AttachmentUpload> files, CancellationToken ct) =>
        WriteAsync(conversation, author, text, files, isOpen: true, ct);

    /// <summary>The first message of a conversation that is not saved yet.</summary>
    public Task<Result<Message>> WriteFirstAsync(
        Conversation conversation, Participant author, string text, IReadOnlyList<AttachmentUpload> files, CancellationToken ct) =>
        WriteAsync(conversation, author, text, files, isOpen: false, ct);

    public Task<Result> EditAsync(Conversation conversation, Guid messageId, string text, CancellationToken ct) =>
        ChangeAsync(conversation, messageId, message => message.Edit(Me, text, clock.GetUtcNow()), ct);

    public Task<Result> DeleteAsync(Conversation conversation, Guid messageId, CancellationToken ct) =>
        ChangeAsync(conversation, messageId, message => message.Delete(Me, clock.GetUtcNow()), ct);

    public Task<Result> HideAsync(Conversation conversation, Participant hider, Guid messageId, CancellationToken ct) =>
        ChangeAsync(conversation, messageId, message =>
            message.Hide(hider, conversation.Participants.Single(p => p.Id == message.ParticipantId), Me, clock.GetUtcNow()), ct);

    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await attachments.DiscardAsync();
            throw;
        }
    }

    private async Task<Result<Message>> WriteAsync(
        Conversation conversation, Participant author, string text, IReadOnlyList<AttachmentUpload> files, bool isOpen, CancellationToken ct)
    {
        // Before the lock: storing a film takes a while.
        Result<AttachmentFile[]> stored = await attachments.StoreAsync(files, ct);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        if (isOpen)
        {
            await LockAsync(conversation, ct);
        }

        Result<Message> written = conversation.Write(author, Me, text, stored.Value!, clock.GetUtcNow());
        if (written.IsFailure)
        {
            await attachments.DiscardAsync();
            return written;
        }

        Message message = written.Value!;
        db.Messages.Add(message);
        db.Outbox().Enqueue(new MessagePosted(Guid.CreateVersion7(), message.SentAt, conversation.Id, message.Id));
        return written;
    }

    /// <summary>Changes one message and keeps the audit entry of it. Two changes to it at the same time come one after
    /// the other, so the entry has the text the message really had.</summary>
    private async Task<Result> ChangeAsync(Conversation conversation, Guid messageId, Func<Message, Result<ConversationAuditEntry>> change, CancellationToken ct)
    {
        await LockAsync(conversation, ct);
        if (await db.Messages.Include(m => m.Attachments).SingleOrDefaultAsync(m => m.Id == messageId && m.ConversationId == conversation.Id, ct) is not { } message)
        {
            return ConversationsErrors.MessageNotFound;
        }

        Result<ConversationAuditEntry> changed = change(message);
        if (changed.IsSuccess)
        {
            db.AuditEntries.Add(changed.Value!);
        }

        return changed;
    }

    /// <summary>A row lock, held by the command's transaction.</summary>
    private async Task LockAsync(Conversation conversation, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM conversations.conversations WHERE \"Id\" = {conversation.Id} FOR UPDATE", ct);
}
