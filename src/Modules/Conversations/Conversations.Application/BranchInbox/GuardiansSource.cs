using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The guardians with access to the student, while the student is one of the children they see.</summary>
internal sealed class GuardiansSource(IStudentDirectory students, ICurrentUser currentUser) : IParticipantSource
{
    public string Key => ParticipantSources.Guardians;

    public string AuthorRole => "Guardian";

    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await students.GetChildrenAsync(me, ct)).Contains(studentId);

    public async Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) =>
        await students.GetGuardiansSeeingAsync(student.Id, ct);
}
