using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.Core;

/// <summary>Knows, at the moment it is asked, who the people behind a participant are. A participant names its source by
/// <see cref="Key"/>.</summary>
internal interface IParticipantSource
{
    string Key { get; }

    /// <summary>What a message written as one of them says its author is.</summary>
    string AuthorRole { get; }

    /// <summary>Whether the signed-in user is one of them, in a conversation about this student.</summary>
    Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct);

    /// <summary>Whether they can write now in a conversation about this student, and edit and delete what they wrote; the
    /// error says why not. Asked about a student the caller is known to reach.</summary>
    Task<Result> MayWriteAsync(Guid studentId, CancellationToken ct);

    /// <summary>Everyone who may be one of them, in a conversation about this student: nobody <see cref="IncludesCallerAsync"/>
    /// says yes to is missing.</summary>
    Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct);

    /// <summary>The users to tell about a message in a conversation about this student. May be fewer than those who take
    /// part.</summary>
    Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct);
}
