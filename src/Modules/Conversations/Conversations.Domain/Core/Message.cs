using SharedKernel;

namespace Conversations.Domain.Core;

internal enum MessageState : short
{
    Normal = 1,
    Edited = 2,

    /// <summary>Deleted by its author.</summary>
    Deleted = 3,

    /// <summary>Taken from view by someone whose participant may hide messages.</summary>
    Hidden = 4,
}

/// <summary>One message. It keeps the participant its author wrote as, so it still says so after they lose that role. A
/// deleted or hidden message keeps its text and files here and is read without them. Not audited in the shared audit
/// trail, which is read by people who take no part in the conversation (see <see cref="ConversationAuditEntry"/>).</summary>
internal sealed class Message
{
    public const int TextMaxLength = 4000;

    private readonly List<Attachment> attachments = [];

    private Message()
    {
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public Guid ParticipantId { get; private set; }
    public Guid AuthorId { get; private set; }

    /// <summary>Empty when the message is only files.</summary>
    public string Text { get; private set; } = string.Empty;

    public DateTimeOffset SentAt { get; private set; }
    public MessageState State { get; private set; }

    /// <summary>When the text was last edited.</summary>
    public DateTimeOffset? EditedAt { get; private set; }

    public IReadOnlyList<Attachment> Attachments => attachments;

    /// <summary>Deleted or hidden: readers get a line in its place.</summary>
    public bool IsGone => State is MessageState.Deleted or MessageState.Hidden;

    /// <summary>A message has text, files or both.</summary>
    public static Result<Message> Create(Guid conversationId, Guid participantId, Guid authorId, string text, IEnumerable<AttachmentFile> files, DateTimeOffset now)
    {
        Message message = new()
        {
            Id = Guid.CreateVersion7(),
            ConversationId = conversationId,
            ParticipantId = participantId,
            AuthorId = authorId,
            Text = text.Trim(),
            SentAt = now,
            State = MessageState.Normal,
        };
        message.attachments.AddRange(files.Select((file, i) => Attachment.Create(message.Id, (short)i, file)));
        return message.Text.Length == 0 && message.attachments.Count == 0 ? ConversationsErrors.TextRequired : message;
    }

    /// <summary>Replaces the text; the files stay. Only the author does, at any time, while <paramref name="caller"/>, the
    /// participant they take part as now, may write. Null when the text is the same: nothing changed.</summary>
    public Result<ConversationAuditEntry?> Edit(Participant caller, Guid by, string text, DateTimeOffset now)
    {
        if (RefusalFor(caller, by) is { } refused)
        {
            return refused;
        }

        string newText = text.Trim();
        if (newText.Length == 0 && attachments.Count == 0)
        {
            return ConversationsErrors.TextRequired;
        }

        if (newText == Text)
        {
            return Result.Success<ConversationAuditEntry?>(null);
        }

        var entry = ConversationAuditEntry.Create(this, ConversationAuditAction.Edited, by, now, newText);
        Text = newText;
        State = MessageState.Edited;
        EditedAt = now;
        return entry;
    }

    /// <summary>Only the author does, at any time, while they may write (see <see cref="Edit"/>).</summary>
    public Result<ConversationAuditEntry?> Delete(Participant caller, Guid by, DateTimeOffset now)
    {
        if (RefusalFor(caller, by) is { } refused)
        {
            return refused;
        }

        var entry = ConversationAuditEntry.Create(this, ConversationAuditAction.Deleted, by, now);
        State = MessageState.Deleted;
        return entry;
    }

    /// <summary>Takes the message from view. <paramref name="hider"/> is the participant the user takes part as,
    /// <paramref name="author"/> the one the message was written as.</summary>
    public Result<ConversationAuditEntry?> Hide(Participant hider, Participant author, Guid by, DateTimeOffset now)
    {
        if (!hider.Moderation.HasFlag(ParticipantModeration.HidesMessages))
        {
            return ConversationsErrors.HidingNotAllowed;
        }

        if (!author.Moderation.HasFlag(ParticipantModeration.MessagesCanBeHidden))
        {
            return ConversationsErrors.CannotBeHidden;
        }

        if (IsGone)
        {
            return ConversationsErrors.MessageGone;
        }

        var entry = ConversationAuditEntry.Create(this, ConversationAuditAction.Hidden, by, now);
        State = MessageState.Hidden;
        return entry;
    }

    private Error? RefusalFor(Participant caller, Guid user) =>
        caller.Permission != ParticipantPermission.ReadAndWrite ? ConversationsErrors.ReadOnly
        : user != AuthorId ? ConversationsErrors.NotAuthor
        : IsGone ? ConversationsErrors.MessageGone
        : null;
}
