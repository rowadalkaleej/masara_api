namespace Conversations.Domain.Core;

internal enum ParticipantPermission : short
{
    Read = 1,
    ReadAndWrite = 2,
}

/// <summary>How a participant is told about a message that another participant wrote.</summary>
internal enum ParticipantNotification : short
{
    InApp = 1,

    /// <summary>In-app, and one message on the recipient's main channel.</summary>
    InAppAndMainChannel = 2,
}

/// <summary>What a participant may do about other people's messages, and what may be done about theirs.</summary>
[Flags]
internal enum ParticipantModeration : short
{
    None = 0,

    /// <summary>Hides messages written as a participant with <see cref="MessagesCanBeHidden"/>.</summary>
    HidesMessages = 1,

    /// <summary>Reads the audit of the conversation: every edit, delete and hide, with the texts.</summary>
    ReadsAudit = 2,

    MessagesCanBeHidden = 4,
}

/// <summary>What a participant sees of the people of the others while they are there, and what the others see of theirs.
/// What is not here is neither returned nor sent, and what is only for those who may not see it is not recorded.</summary>
[Flags]
internal enum ParticipantVisibility : short
{
    None = 0,

    /// <summary>Sees who is online, and when they were last seen, of participants with <see cref="PresenceIsSeen"/>.</summary>
    SeesPresence = 1,

    PresenceIsSeen = 2,

    /// <summary>Sees who read the messages written as this participant, of participants with <see cref="ReadingIsRecorded"/>.</summary>
    SeesReading = 4,

    ReadingIsRecorded = 8,

    /// <summary>Others see who of them is writing. Without it they see only that somebody is.</summary>
    NamedWhenTyping = 16,
}

/// <summary>A participant asked for when a conversation is opened (see <see cref="Participant"/>).</summary>
internal sealed record ParticipantRule(
    string Source, ParticipantPermission Permission, ParticipantNotification Notification, ParticipantModeration Moderation,
    ParticipantVisibility Visibility = ParticipantVisibility.None);

/// <summary>Whom a participant stands for: all the people of a source, or with <see cref="UserId"/> only that one, while the
/// source still counts them among its people.</summary>
internal sealed record ParticipantPeople(string Source, Guid? UserId)
{
    /// <summary>Those of the people the source gave whom the participant stands for.</summary>
    public IEnumerable<Guid> Among(IReadOnlyCollection<Guid> found) => UserId is { } one ? found.Contains(one) ? [one] : [] : found;
}

/// <summary>
/// A group of people who take part in a conversation, or one person who was added to it. The row names the
/// <see cref="Source"/> that knows who they are: the source is asked on every call, so nothing here has to follow a change of
/// access, role or branch. A source knows the people of a student, not of a conversation: for an added person,
/// <see cref="UserId"/> says which of them it is. Someone who is removed and added again gets a new row, so each time they
/// took part is kept.
/// </summary>
internal sealed class Participant
{
    public const int SourceMaxLength = 50;

    private Participant()
    {
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }

    /// <summary>The order the participants were given in (see <see cref="Conversation.TakingPart"/>).</summary>
    public short Position { get; private set; }

    public string Source { get; private set; } = string.Empty;
    public ParticipantPermission Permission { get; private set; }
    public ParticipantNotification Notification { get; private set; }
    public ParticipantModeration Moderation { get; private set; }
    public ParticipantVisibility Visibility { get; private set; }

    /// <summary>The person who was added; null for a group.</summary>
    public Guid? UserId { get; private set; }

    public Guid? AddedBy { get; private set; }
    public DateTimeOffset? AddedAt { get; private set; }
    public Guid? RemovedBy { get; private set; }

    /// <summary>Since then the row only says what was.</summary>
    public DateTimeOffset? RemovedAt { get; private set; }

    public bool CanWrite => Permission == ParticipantPermission.ReadAndWrite;

    public static Participant Create(Guid conversationId, short position, ParticipantRule rule) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = conversationId,
        Position = position,
        Source = rule.Source,
        Permission = rule.Permission,
        Notification = rule.Notification,
        Moderation = rule.Moderation,
        Visibility = rule.Visibility,
    };

    public static Participant CreateForPerson(Guid conversationId, short position, ParticipantRule rule, Guid userId, Guid by, DateTimeOffset now)
    {
        Participant participant = Create(conversationId, position, rule);
        participant.UserId = userId;
        participant.AddedBy = by;
        participant.AddedAt = now;
        return participant;
    }

    /// <summary>The same participant for someone who only reads, with no more than this of what it sees and does otherwise. Not
    /// a row of its own: it is never saved.</summary>
    public Participant AsReader(ParticipantModeration moderation, ParticipantVisibility visibility) => new()
    {
        Id = Id,
        ConversationId = ConversationId,
        Position = Position,
        Source = Source,
        Permission = ParticipantPermission.Read,
        Notification = Notification,
        Moderation = Moderation & moderation,
        Visibility = Visibility & visibility,
        UserId = UserId,
        AddedBy = AddedBy,
        AddedAt = AddedAt,
    };

    public ParticipantPeople People() => new(Source, UserId);

    /// <summary>False when it is the permission they have.</summary>
    public bool Allow(ParticipantPermission permission)
    {
        bool isNew = Permission != permission;
        Permission = permission;
        return isNew;
    }

    public void Remove(Guid by, DateTimeOffset now)
    {
        RemovedBy = by;
        RemovedAt = now;
    }
}
