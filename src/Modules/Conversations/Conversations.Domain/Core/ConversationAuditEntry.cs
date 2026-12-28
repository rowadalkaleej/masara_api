namespace Conversations.Domain.Core;

internal enum ConversationAuditAction : short
{
    Edited = 1,
    Deleted = 2,
    Hidden = 3,

    /// <summary>The whole conversation.</summary>
    ConversationHidden = 4,

    /// <summary>To another student.</summary>
    ConversationMoved = 5,

    /// <summary>A report was taken out of the conversation.</summary>
    ReportRemoved = 6,
}

/// <summary>
/// What was done to a message: by whom, when, the text it had and the names of its files. Or what was done to the whole
/// conversation: by whom, when and why. Or which report was taken out of it: by whom and when. Written once and never changed or removed. This is the conversations' own store, not
/// the shared audit log: the Platform Administrator reads that one, and no conversation.
/// </summary>
internal sealed class ConversationAuditEntry
{
    public const int ReasonMaxLength = 500;

    private ConversationAuditEntry()
    {
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }

    /// <summary>Null when it is about the whole conversation or about a report.</summary>
    public Guid? MessageId { get; private set; }

    public ConversationAuditAction Action { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset At { get; private set; }

    /// <summary>The text before an edit, or the text that was deleted or hidden. Empty when it is about the whole
    /// conversation or about a report.</summary>
    public string OldText { get; private set; } = string.Empty;

    /// <summary>The text after an edit.</summary>
    public string? NewText { get; private set; }

    /// <summary>The names of the files the message had, in their order. The names only: a file of a deleted or hidden
    /// message is out of reach of everyone.</summary>
    public string[] FileNames { get; private set; } = [];

    /// <summary>Given for what is done to the whole conversation.</summary>
    public string? Reason { get; private set; }

    /// <summary>The student a moved conversation was about before.</summary>
    public Guid? FromStudentId { get; private set; }

    /// <summary>The student it is about since the move.</summary>
    public Guid? ToStudentId { get; private set; }

    /// <summary>The report that was taken out: the newest version at that time.</summary>
    public Guid? ReportId { get; private set; }

    /// <summary>The period of that report, with <see cref="ReportLastDay"/>.</summary>
    public DateOnly? ReportFirstDay { get; private set; }

    public DateOnly? ReportLastDay { get; private set; }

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
        FileNames = [.. message.Attachments.OrderBy(a => a.Position).Select(a => a.FileName)],
    };

    public static ConversationAuditEntry CreateForHiding(Conversation conversation, Guid by, DateTimeOffset now, string reason) =>
        CreateForAll(conversation, ConversationAuditAction.ConversationHidden, by, now, reason);

    /// <summary>Made before the conversation moves.</summary>
    public static ConversationAuditEntry CreateForMove(Conversation conversation, Guid toStudentId, Guid by, DateTimeOffset now, string reason)
    {
        ConversationAuditEntry entry = CreateForAll(conversation, ConversationAuditAction.ConversationMoved, by, now, reason);
        entry.FromStudentId = conversation.StudentId;
        entry.ToStudentId = toStudentId;
        return entry;
    }

    public static ConversationAuditEntry CreateForReport(
        Conversation conversation, Guid reportId, DateOnly firstDay, DateOnly lastDay, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = conversation.Id,
        Action = ConversationAuditAction.ReportRemoved,
        UserId = by,
        At = now,
        ReportId = reportId,
        ReportFirstDay = firstDay,
        ReportLastDay = lastDay,
    };

    private static ConversationAuditEntry CreateForAll(
        Conversation conversation, ConversationAuditAction action, Guid by, DateTimeOffset now, string reason) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ConversationId = conversation.Id,
            Action = action,
            UserId = by,
            At = now,
            Reason = reason,
        };
}
