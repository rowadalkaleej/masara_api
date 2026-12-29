using BuildingBlocks.Events;

namespace Conversations.Contracts;

/// <summary>A message was written in a conversation. It carries no text: who may read it is asked when it is read.</summary>
public sealed record MessagePosted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId, Guid MessageId) : IIntegrationEvent;

/// <summary>A care team member was added to a conversation. <paramref name="ParticipantId"/> is this time they were added:
/// someone who is removed and added again gets another.</summary>
public sealed record ConversationMemberAdded(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId, Guid ParticipantId) : IIntegrationEvent;

/// <summary>A conversation has waited for a Supervisor longer than the response time, and the Supervisors are to be
/// reminded now. Published once for each time it waits, on a working day of the branch from 08:00 and before 20:00.</summary>
public sealed record ConversationOverdue(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId) : IIntegrationEvent;

/// <summary>The Supervisors have dealt with what was written in the conversation so far: one of them or the Head Supervisor wrote, or it
/// was closed or hidden. Published each time, whether or not it waited for them.</summary>
public sealed record ConversationAnswered(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId) : IIntegrationEvent;

/// <summary>Someone was shown the conversation up to this message. Published each time they are, also when they had read as
/// far before. No message when the conversation had none.</summary>
public sealed record ConversationRead(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId, Guid UserId, Guid? MessageId) : IIntegrationEvent;

/// <summary>A Supervisor sent an activity request. It stands for its first message as well, if there is one: the guardians are told
/// once.</summary>
public sealed record ActivityRequestOpened(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId) : IIntegrationEvent;

/// <summary>A guardian asked for a progress report without a note. With one, <see cref="MessagePosted"/> tells of it.</summary>
public sealed record ReportRequestOpened(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId) : IIntegrationEvent;

/// <summary>A Supervisor answered a report request with a progress report. <paramref name="LinkId"/> is this time it was linked.</summary>
/// <param name="PublishedReportId">The report whose publishing linked it; null when a Supervisor linked it by hand.</param>
public sealed record ReportLinkedToRequest(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId, Guid LinkId, Guid? PublishedReportId = null) : IIntegrationEvent;

/// <summary>A Supervisor took a progress report out of a report request again. <paramref name="LinkId"/> is the time it was linked.</summary>
public sealed record ReportLinkRemoved(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId, Guid LinkId) : IIntegrationEvent;
