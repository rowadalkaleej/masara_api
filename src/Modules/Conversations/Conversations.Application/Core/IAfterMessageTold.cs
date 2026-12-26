using Conversations.Domain.Core;

namespace Conversations.Application.Core;

/// <summary>What is built on the core and has something to do once the participants were told about a message. In the same transaction,
/// after every message, and by the state things are in then: that can be long after the message.</summary>
internal interface IAfterMessageTold
{
    Task HandleAsync(Message message, Participant author, CancellationToken ct);
}
