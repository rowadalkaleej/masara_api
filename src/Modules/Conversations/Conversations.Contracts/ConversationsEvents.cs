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

/// <summary>The conversation does not wait for the Supervisors any more: one of them or the Head Supervisor replied, or it was
/// closed or hidden. Published for each reply, also when it did not wait for them before.</summary>
public sealed record ConversationAnswered(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId) : IIntegrationEvent;

/// <summary>Someone has been shown the conversation further than before. Of those whose reading is not recorded it is not known
/// how far they were, so for them it is published each time.</summary>
public sealed record ConversationRead(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId, Guid UserId) : IIntegrationEvent;
