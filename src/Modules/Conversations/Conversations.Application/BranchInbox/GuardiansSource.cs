using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using Identity.Contracts.Users;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The guardians with access to the student, while the student is one of the children they see.</summary>
internal sealed class GuardiansSource(IStudentDirectory students, IUserDirectory users, ICurrentUser currentUser) : IParticipantSource
{
    public string Key => ParticipantSources.Guardians;

    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await students.GetChildrenAsync(me, ct)).Contains(studentId);

    /// <summary>Those whose account is active: a deactivated one keeps its link to the student.</summary>
    public async Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) =>
        [.. (await users.GetManyAsync(await students.GetGuardiansSeeingAsync(student.Id, ct), ct)).Where(u => u.IsActive).Select(u => u.Id)];
}
