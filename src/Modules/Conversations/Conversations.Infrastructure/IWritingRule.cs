using Conversations.Domain.Core;
using SharedKernel;

namespace Conversations.Infrastructure;

/// <summary>What is built on the core and can end or stop the writing in a conversation, for everyone in it. Asked before each message, edit and delete, with
/// the conversation locked for the change, and before one is opened that is not saved yet.</summary>
internal interface IWritingRule
{
    /// <summary>Why nobody writes in it; null when it has nothing against it.</summary>
    Task<Error?> RefusalAsync(Conversation conversation, CancellationToken ct);

    /// <summary>Whether it stops everything else that people do to the conversation too: closing, hiding, moving, and changing the members.</summary>
    bool StopsEveryChange => false;
}
