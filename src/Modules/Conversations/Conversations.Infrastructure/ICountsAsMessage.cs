namespace Conversations.Infrastructure;

/// <summary>What is built on the core and puts something in a conversation that counts as a message of who did it, without being one.</summary>
internal interface ICountsAsMessage
{
    /// <summary>Who did so before that moment.</summary>
    Task<IReadOnlyCollection<Guid>> GetAuthorsAsync(Guid conversationId, DateTimeOffset before, CancellationToken ct);

    /// <summary>Records that this user, whose reading is recorded, read the conversation now. The caller saves.</summary>
    Task ReadAsync(Guid conversationId, Guid userId, CancellationToken ct);
}
