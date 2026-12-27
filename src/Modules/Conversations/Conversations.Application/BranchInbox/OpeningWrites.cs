using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

/// <summary>Opens a conversation of the branch inbox, the same for every kind. Who may, and what else the kind stores, is for its
/// handler.</summary>
internal sealed class OpeningWrites(
    ConversationsDbContext db, ConversationAccess access, AttachmentWrites attachments, ConversationWrites writes, ConversationReads reads,
    LiveWrites live, ICurrentUser currentUser, TimeProvider clock)
{
    /// <summary>One that is not saved yet, to ask who the caller would be in it.</summary>
    public Conversation New(Guid studentId, string title) =>
        Conversation.Open(studentId, title, InboxParticipants.Rules, currentUser.UserId ?? Guid.Empty, clock.GetUtcNow());

    /// <summary>Saves it with its first message, if there is one, and with what the handler added.</summary>
    /// <param name="author">As whom the caller opens it, which says whom it waits for.</param>
    /// <param name="reader">As whom the caller reads it: a Supervisor who is a guardian of the student too reads as a guardian.</param>
    /// <param name="files">Of the message.</param>
    /// <param name="tellsOfMessage">False when the handler has the others told of the conversation itself.</param>
    public async Task<Result<ConversationDetails>> OpenAsync(
        Conversation conversation, ConversationKind kind, Participant author, Participant reader, string message, IReadOnlyList<AttachmentUpload> files,
        CancellationToken ct, bool tellsOfMessage = true)
    {
        Result allowed = await access.MayWriteAsync(conversation, author, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        Result<AttachmentFile[]> stored = await attachments.StoreAsync(files, ct);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        db.Conversations.Add(conversation);
        Guid? firstMessage = null;
        if (!string.IsNullOrWhiteSpace(message) || files.Count > 0)
        {
            Result<Message> written = writes.WriteFirst(conversation, author, message, stored.Value!, tellsOfMessage);
            if (written.IsFailure)
            {
                return written.Error;
            }

            firstMessage = written.Value!.Id;
        }

        var entry = InboxEntry.Create(conversation, kind, author);
        db.InboxEntries.Add(entry);
        live.TellAfterCommit(conversation, LiveEventNames.ConversationOpened,
            new LiveConversationOpened(conversation.Id, firstMessage, entry.Status.ToString(), conversation.LastMessageAt));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(conversation, reader, ct);
    }
}
