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

    /// <summary>Since then nobody changes it, and only those who may act on the history of conversations still read it. It is
    /// never shown again.</summary>
    public DateTimeOffset? HiddenAt { get; private set; }

    public bool IsHidden => HiddenAt is not null;

    /// <summary>All there ever were: messages keep naming someone who was removed.</summary>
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

    /// <summary>Those who take part now. A user found in two takes part as the first: who may write comes before who only reads,
    /// a group before someone who was added, and then the order they were given in.</summary>
    public IEnumerable<Participant> TakingPart() => participants.Where(p => p.RemovedAt is null)
        .OrderByDescending(p => p.CanWrite).ThenBy(p => p.UserId is not null).ThenBy(p => p.Position);

    /// <summary>The participant this person was added as, unless they were removed.</summary>
    public Participant? FindAdded(Guid userId) => participants.SingleOrDefault(p => p.UserId == userId && p.RemovedAt is null);

    /// <summary>Adds one person of the source the rule names.</summary>
    public Result<Participant> Add(ParticipantRule rule, Guid userId, Guid by, DateTimeOffset now)
    {
        if (FindAdded(userId) is not null)
        {
            return ConversationsErrors.MemberAlreadyAdded;
        }

        var added = Participant.CreateForPerson(Id, (short)(participants.Max(p => p.Position) + 1), rule, userId, by, now);
        participants.Add(added);
        return added;
    }

    /// <summary>Takes the whole conversation from view. Nothing of it is erased.</summary>
    public Result<ConversationAuditEntry> Hide(Guid by, string reason, DateTimeOffset now)
    {
        if (IsHidden)
        {
            return ConversationsErrors.AlreadyHidden;
        }

        HiddenAt = now;
        return ConversationAuditEntry.CreateForHiding(this, by, now, reason);
    }

    /// <summary>Makes it a conversation about another student, whose people take part from now on. Those who were added
    /// were added for the first student: they are removed.</summary>
    public Result<ConversationAuditEntry> MoveTo(Guid studentId, Guid by, string reason, DateTimeOffset now)
    {
        if (IsHidden)
        {
            return ConversationsErrors.AlreadyHidden;
        }

        var entry = ConversationAuditEntry.CreateForMove(this, studentId, by, now, reason);
        StudentId = studentId;
        foreach (Participant added in participants.Where(p => p.UserId is not null && p.RemovedAt is null))
        {
            added.Remove(by, now);
        }

        return entry;
    }

    /// <summary>Something that is no message but counts as one came into it.</summary>
    public void CountAsMessage(DateTimeOffset now) => LastMessageAt = now;

    /// <summary>A message by <paramref name="authorId"/>, who takes part as <paramref name="author"/>.</summary>
    public Result<Message> Write(Participant author, Guid authorId, string text, IEnumerable<AttachmentFile> files, DateTimeOffset now)
    {
        if (!author.CanWrite)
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
