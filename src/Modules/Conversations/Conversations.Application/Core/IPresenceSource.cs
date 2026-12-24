namespace Conversations.Application.Core;

/// <summary>A source of participants whose presence others may see. It can also be asked the other way round, so that a user
/// who comes online is told to the right people.</summary>
internal interface IPresenceSource : IParticipantSource
{
    /// <summary>The students in whose conversations this user is one of them.</summary>
    Task<IReadOnlySet<Guid>> GetStudentsAsync(Guid userId, CancellationToken ct);

    /// <summary>Which of these users are one of them, for any student.</summary>
    Task<IReadOnlySet<Guid>> GetPeopleAmongAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}
