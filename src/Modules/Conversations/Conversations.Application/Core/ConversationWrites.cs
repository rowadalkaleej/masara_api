using BuildingBlocks;
using BuildingBlocks.Outbox;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>What the signed-in user does to conversations: adds messages, which the other participants are notified of once
/// saved, and edits, deletes and hides them, which nobody is notified of and which leaves an audit entry each. Open live
/// connections are told about all of it. The conversation is one the handler opened (see
/// <see cref="ConversationAccess.OpenAsync"/>), so changes to it come one after the other. The handler saves.</summary>
internal sealed class ConversationWrites(
    ConversationsDbContext db, LiveWrites live, TypingWrites typing, ICurrentUser currentUser, TimeProvider clock)
{
    private Guid Me => currentUser.UserId ?? Guid.Empty;

    /// <summary>A message in a conversation that is there already.</summary>
    public Result<Message> Write(Conversation conversation, Participant author, string text, IReadOnlyList<AttachmentFile> files)
    {
        Result<Message> written = WriteFirst(conversation, author, text, files);
        if (written.IsSuccess)
        {
            Message message = written.Value!;
            typing.EndAfterCommit(conversation, author);
            live.TellAfterCommit(conversation, LiveEventNames.MessagePosted, new LiveMessagePosted(conversation.Id, message.Id, message.SentAt));
        }

        return written;
    }

    /// <summary>The first message of a conversation that is not saved yet. The handler tells the live connections that the
    /// conversation is new.</summary>
    /// <param name="isTold">False when the handler has the others told of the whole conversation instead of the message.</param>
    public Result<Message> WriteFirst(
        Conversation conversation, Participant author, string text, IReadOnlyList<AttachmentFile> files, bool isTold = true)
    {
        Result<Message> written = conversation.Write(author, Me, text, files, clock.GetUtcNow());
        if (written.IsSuccess)
        {
            Message message = written.Value!;
            db.Messages.Add(message);
            if (isTold)
            {
                db.Outbox().Enqueue(new MessagePosted(Guid.CreateVersion7(), message.SentAt, conversation.Id, message.Id));
            }
        }

        return written;
    }

    public Task<Result> EditAsync(Conversation conversation, Participant caller, Guid messageId, string text, CancellationToken ct) =>
        ChangeAsync(conversation, messageId, message => message.Edit(caller, Me, text, clock.GetUtcNow()), ct);

    public Task<Result> DeleteAsync(Conversation conversation, Participant caller, Guid messageId, CancellationToken ct) =>
        ChangeAsync(conversation, messageId, message => message.Delete(caller, Me, clock.GetUtcNow()), ct);

    public Task<Result> HideAsync(Conversation conversation, Participant hider, Guid messageId, CancellationToken ct) =>
        ChangeAsync(conversation, messageId, message =>
            message.Hide(hider, conversation.Participants.Single(p => p.Id == message.ParticipantId), Me, clock.GetUtcNow()), ct);

    /// <summary>Changes one message and keeps the audit entry of it, with the text the message had.</summary>
    private async Task<Result> ChangeAsync(Conversation conversation, Guid messageId, Func<Message, Result<ConversationAuditEntry?>> change, CancellationToken ct)
    {
        if (await db.Messages.Include(m => m.Attachments).SingleOrDefaultAsync(m => m.Id == messageId && m.ConversationId == conversation.Id, ct) is not { } message)
        {
            return ConversationsErrors.MessageNotFound;
        }

        Result<ConversationAuditEntry?> changed = change(message);
        if (changed.Value is { } entry)
        {
            db.AuditEntries.Add(entry);
            live.TellAfterCommit(conversation, LiveEventNames.MessageChanged, new LiveMessageChanged(conversation.Id, message.Id, entry.Action.ToString()));
        }

        return changed;
    }
}
