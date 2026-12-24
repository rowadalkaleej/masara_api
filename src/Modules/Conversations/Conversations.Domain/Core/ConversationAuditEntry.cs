namespace Conversations.Domain.Core;

internal enum ConversationAuditAction : short
{
    Edited = 1,
    Deleted = 2,
    Hidden = 3,
}

/// <summary>
/// What was done to a message: by whom, when, and the text it had. Written once and never changed or removed. This is
/// the conversations' own store, not the shared audit log: administrators read that one, and take no part in
/// conversations.
/// </summary>
internal sealed class ConversationAuditEntry
{
    public const int ReasonMaxLength = 500;

    private ConversationAuditEntry()
    {
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public Guid MessageId { get; private set; }
    public ConversationAuditAction Action { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset At { get; private set; }

    /// <summary>The text before an edit, or the text that was deleted or hidden.</summary>
    public string OldText { get; private set; } = string.Empty;

    /// <summary>The text after an edit.</summary>
    public string? NewText { get; private set; }

    /// <summary>No action asks for one yet.</summary>
    public string? Reason { get; private set; }

    /// <summary>Made before the message changes, so it holds the text as it was.</summary>
    public static ConversationAuditEntry Create(Message message, ConversationAuditAction action, Guid by, DateTimeOffset now, string? newText = null) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = message.ConversationId,
        MessageId = message.Id,
        Action = action,
        UserId = by,
        At = now,
        OldText = message.Text,
        NewText = newText,
    };
}
