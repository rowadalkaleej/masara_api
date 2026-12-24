namespace Conversations.Domain.Core;

/// <summary>How far one user has read one conversation: up to and including this message. It only moves forward. When each
/// message was first read is kept apart (<see cref="MessageRead"/>), so moving it changes no earlier time.</summary>
internal sealed class ReadMark
{
    private ReadMark()
    {
    }

    public Guid ConversationId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid MessageId { get; private set; }

    /// <summary>With the id, the place of the message in the order messages are read in.</summary>
    public DateTimeOffset MessageSentAt { get; private set; }

    public static ReadMark Create(Guid conversationId, Guid userId, Guid messageId, DateTimeOffset messageSentAt) => new()
    {
        ConversationId = conversationId,
        UserId = userId,
        MessageId = messageId,
        MessageSentAt = messageSentAt,
    };

    public bool Covers(Guid messageId, DateTimeOffset messageSentAt) =>
        messageSentAt < MessageSentAt || messageSentAt == MessageSentAt && messageId.CompareTo(MessageId) <= 0;

    /// <summary>Does nothing when the message is already covered.</summary>
    public void MoveTo(Guid messageId, DateTimeOffset messageSentAt)
    {
        if (!Covers(messageId, messageSentAt))
        {
            (MessageId, MessageSentAt) = (messageId, messageSentAt);
        }
    }
}

/// <summary>That a user read a message, and when they first did. Written once.</summary>
internal sealed class MessageRead
{
    private MessageRead()
    {
    }

    public Guid MessageId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset ReadAt { get; private set; }

    public static MessageRead Create(Guid messageId, Guid userId, DateTimeOffset now) => new() { MessageId = messageId, UserId = userId, ReadAt = now };
}
