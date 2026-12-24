using BuildingBlocks.Events;

namespace Conversations.Contracts;

/// <summary>A message was written in a conversation. It carries no text: who may read it is asked when it is read.</summary>
public sealed record MessagePosted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ConversationId, Guid MessageId) : IIntegrationEvent;
