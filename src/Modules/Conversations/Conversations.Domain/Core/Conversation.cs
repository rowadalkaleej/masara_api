using SharedKernel;

namespace Conversations.Domain.Core;

/// <summary>
/// A titled exchange of messages about one student. Who takes part, and whether they may write, is data
/// (<see cref="Participants"/>): the core has any number of participants and knows none of them by name.
/// </summary>
internal sealed class Conversation
{
    public const int TitleMaxLength = 150;

    private readonly List<Participant> participants = [];

    private Conversation()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public Guid OpenedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }
    public DateTimeOffset LastMessageAt { get; private set; }

    public IReadOnlyList<Participant> Participants => participants;

    public static Conversation Open(Guid studentId, string title, IEnumerable<ParticipantRule> rules, Guid by, DateTimeOffset now)
    {
        Conversation conversation = new()
        {
            Id = Guid.CreateVersion7(),
            StudentId = studentId,
            Title = title.Trim(),
            OpenedBy = by,
            OpenedAt = now,
            LastMessageAt = now,
        };
        conversation.participants.AddRange(rules.Select((rule, i) => Participant.Create(conversation.Id, (short)i, rule)));
        return conversation;
    }

    /// <summary>A message by <paramref name="authorId"/>, who takes part as <paramref name="author"/>.</summary>
    public Result<Message> Write(Participant author, Guid authorId, string text, IEnumerable<AttachmentFile> files, DateTimeOffset now)
    {
        if (author.Permission != ParticipantPermission.ReadAndWrite)
        {
            return ConversationsErrors.ReadOnly;
        }

        Result<Message> written = Message.Create(Id, author.Id, authorId, text, files, now);
        if (written.IsSuccess)
        {
            LastMessageAt = now;
        }

        return written;
    }
}
