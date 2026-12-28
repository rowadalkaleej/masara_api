using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Conversations.Contracts;

/// <summary>One event of a live connection: its name (the <c>event</c> field) and what is sent as JSON. An event says what
/// changed, never the text of a message: the client reads that where access is checked again.</summary>
public sealed record LiveEvent(string Name, object Data);

/// <summary>The names of the live events, with what each of them carries.</summary>
public static class LiveEventNames
{
    /// <summary>The first event of every connection (<see cref="LiveConnected"/>). What changes after it is told; what
    /// changed before it is read.</summary>
    public const string Connected = "connected";

    /// <summary>Nothing changed; the connection still works (an empty object).</summary>
    public const string KeepAlive = "keepAlive";

    /// <summary><see cref="LiveMessagePosted"/></summary>
    public const string MessagePosted = "messagePosted";

    /// <summary><see cref="LiveMessageChanged"/></summary>
    public const string MessageChanged = "messageChanged";

    /// <summary><see cref="LiveConversationOpened"/></summary>
    public const string ConversationOpened = "conversationOpened";

    /// <summary><see cref="LiveStatusChanged"/></summary>
    public const string StatusChanged = "statusChanged";

    /// <summary><see cref="LiveConversationOverdue"/></summary>
    public const string ConversationOverdue = "conversationOverdue";

    /// <summary><see cref="LiveMembersChanged"/></summary>
    public const string MembersChanged = "membersChanged";

    /// <summary><see cref="LiveActivitiesChanged"/></summary>
    public const string ActivitiesChanged = "activitiesChanged";

    /// <summary><see cref="LiveReportsChanged"/></summary>
    public const string ReportsChanged = "reportsChanged";

    /// <summary><see cref="LiveConversationGone"/></summary>
    public const string ConversationGone = "conversationGone";

    /// <summary><see cref="LiveTyping"/></summary>
    public const string Typing = "typing";

    /// <summary>A guardian came online or went offline, for those who see it (<see cref="ConversationPresence"/>). It is about
    /// the person, in every conversation they are in.</summary>
    public const string Presence = "presence";

    /// <summary><see cref="LiveMessagesRead"/></summary>
    public const string MessagesRead = "messagesRead";

    /// <summary>The last event of a connection the server closes for a reason the client should know
    /// (<see cref="LiveClosed"/>). A connection that ends without it may be opened again.</summary>
    public const string Closed = "closed";
}

/// <summary><see cref="Reason"/> is one of <see cref="LiveClosedReasons"/>.</summary>
public sealed record LiveClosed(string Reason);

public static class LiveClosedReasons
{
    /// <summary>The user opened more connections than they may have, and this was the oldest. Opening it again by itself
    /// would close the next.</summary>
    public const string TooManyConnections = "tooManyConnections";
}

/// <summary>A connection on which nothing at all came for clearly longer than <see cref="KeepAliveSeconds"/> is dead.</summary>
public sealed record LiveConnected(int KeepAliveSeconds);

public sealed record LiveKeepAlive;

public sealed record LiveMessagePosted(Guid ConversationId, Guid MessageId, DateTimeOffset LastMessageAt);

/// <summary><see cref="Change"/> is the new state of the message: <c>Edited</c>, <c>Deleted</c> or <c>Hidden</c>.</summary>
public sealed record LiveMessageChanged(Guid ConversationId, Guid MessageId, string Change);

/// <summary>A new conversation, with its first message; null when it has none.</summary>
public sealed record LiveConversationOpened(Guid ConversationId, Guid? MessageId, string Status, DateTimeOffset LastMessageAt);

/// <summary>Two changes made close together may arrive in the wrong order. Clients compare <see cref="LastMessageAt"/> and
/// leave out an event that is older than what they show; closing keeps the time of the last message. The truth is what reading
/// the conversation gives.</summary>
public sealed record LiveStatusChanged(Guid ConversationId, string Status, DateTimeOffset LastMessageAt);

/// <summary>The conversation is overdue: for the Supervisors and the Organization Administrator, once for each time it waits
/// for a Supervisor. It is told together with the reminder, on a working day of the branch from 08:00 and before 20:00, so
/// the inbox may show the mark hours or days before. The mark ends when the status changes. A change of the response time or
/// of the branch's calendar is not told: the truth is what reading the inbox gives.</summary>
public sealed record LiveConversationOverdue(Guid ConversationId);

/// <summary>A care team member was added or removed, or got another permission. Also told to the one who was removed: reading
/// the conversation then says that it is not theirs any more.</summary>
public sealed record LiveMembersChanged(Guid ConversationId);

/// <summary>An activity was marked done, or its mark was taken off.</summary>
public sealed record LiveActivitiesChanged(Guid ConversationId);

/// <summary>A progress report was linked to a report request, which moves <see cref="LastMessageAt"/> as a message does, or the link was removed.</summary>
public sealed record LiveReportsChanged(Guid ConversationId, DateTimeOffset LastMessageAt);

/// <summary>The whole conversation was hidden, or moved to another student. Told to everyone who had it: for
/// most of them, reading it now says that it is not there; whoever still has it, as the Head Supervisor has, reads it again. Those who get a moved one
/// are told as if it were opened: <see cref="LiveConversationOpened"/>.</summary>
public sealed record LiveConversationGone(Guid ConversationId);

/// <summary>Somebody on the other side is writing, for <see cref="ForSeconds"/> unless it is said again; 0 when they stopped.
/// <see cref="Role"/> is <c>Guardian</c> or <c>Supervisor</c>. Who it is, is there only when the reader may know: a guardian
/// is told no more than that a Supervisor is writing.</summary>
public sealed record LiveTyping(
    Guid ConversationId,
    string Role,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? UserId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NameEn,
    int ForSeconds);

/// <summary>A guardian read the conversation up to and including <see cref="MessageId"/>. Messages they had read before keep
/// their time.</summary>
public sealed record LiveMessagesRead(Guid ConversationId, Guid MessageId, Guid UserId, string Name, string? NameEn, DateTimeOffset ReadAt);

/// <summary>The caller is writing in the conversation. Sent again every few seconds while they are; it ends with their
/// message, or by itself. Nothing is stored.</summary>
public sealed record TypeInConversationCommand(Guid ConversationId) : ICommand;

/// <summary>Whether the caller's <see cref="TypeInConversationCommand"/> was accepted and told within the last second, so
/// that saying it again changes nothing. Never true for someone who was not allowed to write there then.</summary>
public sealed record IsTypingJustToldQuery(Guid ConversationId) : IQuery<bool>;

/// <summary>The caller was shown the conversation up to and including this message. Recorded for guardians; accepted from
/// everyone else, and recorded nowhere. Marks the caller's notifications of the conversation as read. The message is left out only while the
/// conversation has none.</summary>
public sealed record ReadConversationCommand(Guid ConversationId, Guid? MessageId) : ICommand;

/// <summary>
/// Opens the live connection of the signed-in user: the changes of every conversation they take part in at the moment a
/// change is sent. It ends when the sign-in does, at <see cref="SignInEnds"/> or when the session is revoked.
/// <see cref="Abort"/> cuts the connection of a client that no longer takes what is sent.
/// </summary>
public sealed record OpenLiveConnectionQuery(DateTimeOffset SignInEnds, Action Abort) : IQuery<IAsyncEnumerable<LiveEvent>>;
