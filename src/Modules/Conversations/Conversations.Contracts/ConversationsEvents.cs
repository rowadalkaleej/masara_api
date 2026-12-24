using BuildingBlocks.Events;

namespace Conversations.Contracts;

/// <summary>A message was written in a conversation. It carries no text: who may read it is asked when it is read.</summary>
public sealed record MessagePosted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId, Guid MessageId) : IIntegrationEvent;

/// <summary>A conversation has waited for a Supervisor longer than the response time. Published once for each time it waits.</summary>
public sealed record ConversationOverdue(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId) : IIntegrationEvent;
