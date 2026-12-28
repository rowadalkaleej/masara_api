using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.Core;

/// <summary>Knows, at the moment it is asked, who the people behind a participant are. A participant names its source by
/// <see cref="Key"/>. A source answers for a student: whom of its people a participant stands for in one conversation is on the
/// participant (see <see cref="Domain.Core.ParticipantPeople"/>), and whoever asks narrows the answer to them.</summary>
internal interface IParticipantSource
{
    string Key { get; }

    /// <summary>What a message written as one of them says its author is.</summary>
    string AuthorRole { get; }

    /// <summary>Whether they take part, and are told, as guardians of the student: in the Guardian portal, and not as staff.</summary>
    bool AreGuardians => false;

    /// <summary>Whether the signed-in user is one of them, in a conversation about this student.</summary>
    Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct);

    /// <summary>Whether the signed-in user still reads the conversations about this student, without being one of them any
    /// more.</summary>
    Task<bool> StillReadsAsync(Guid studentId, CancellationToken ct) => Task.FromResult(false);

    /// <summary>Whether the signed-in user is the one of them who may act on the history of a conversation about this student: hide
    /// all of it, and still read it then. Asked whichever participant they are placed as.</summary>
    Task<bool> MayActOnHistoryAsync(Guid studentId, CancellationToken ct) => Task.FromResult(false);

    /// <summary>Whether they can write now in a conversation about this student, and edit and delete what they wrote; the
    /// error says why not. Asked about a student the caller is known to reach.</summary>
    Task<Result> MayWriteAsync(Guid studentId, CancellationToken ct);

    /// <summary>Everyone who may be one of them, in a conversation about this student: nobody <see cref="IncludesCallerAsync"/>
    /// says yes to is missing.</summary>
    Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct);

    /// <summary>The users to tell about a message in a conversation about this student. May be fewer than those who take
    /// part.</summary>
    Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct);

    /// <summary>The users who are told about a message only in a conversation they wrote in before, and then whoever wrote
    /// it.</summary>
    Task<IReadOnlyCollection<Guid>> GetUsersToTellOfRepliesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyCollection<Guid>>([]);
}
