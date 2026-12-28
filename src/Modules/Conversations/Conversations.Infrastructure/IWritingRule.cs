using SharedKernel;

namespace Conversations.Infrastructure;

/// <summary>What is built on the core and can end the writing in a conversation, for everyone in it. Asked before each message, edit and delete, with the
/// conversation locked for the change.</summary>
internal interface IWritingRule
{
    /// <summary>Why nobody writes in it any more; null when it has nothing against it.</summary>
    Task<Error?> RefusalAsync(Guid conversationId, CancellationToken ct);
}
