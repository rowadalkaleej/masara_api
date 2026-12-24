namespace Conversations.Domain.Core;

/// <summary>One message. It keeps the participant its author wrote as, so it still says so after they lose that role.
/// Not audited: the audit trail is read by people who take no part in the conversation.</summary>
internal sealed class Message
{
    public const int TextMaxLength = 4000;

    private Message()
    {
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public Guid ParticipantId { get; private set; }
    public Guid AuthorId { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public DateTimeOffset SentAt { get; private set; }

    public static Message Create(Guid conversationId, Guid participantId, Guid authorId, string text, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = conversationId,
        ParticipantId = participantId,
        AuthorId = authorId,
        Text = text.Trim(),
        SentAt = now,
    };
}
