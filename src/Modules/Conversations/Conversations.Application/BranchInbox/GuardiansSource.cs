using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using Identity.Contracts.Users;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The guardians with access to the student, while the student is one of the children they see.</summary>
internal sealed class GuardiansSource(IStudentDirectory students, IUserDirectory users, ICurrentUser currentUser) : IPresenceSource
{
    public string Key => ParticipantSources.Guardians;

    public string AuthorRole => "Guardian";

    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await students.GetChildrenAsync(me, ct)).Contains(studentId);

    public Task<IReadOnlySet<Guid>> GetStudentsAsync(Guid userId, CancellationToken ct) => students.GetChildrenAsync(userId, ct);

    public Task<IReadOnlySet<Guid>> GetPeopleAmongAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) => students.GetGuardiansAmongAsync(userIds, ct);

    public async Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct) =>
        await students.GetGuardiansSeeingAsync(student.Id, ct);

    /// <summary>Those whose account is active: a deactivated one keeps its link to the student.</summary>
    public async Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) =>
        [.. (await users.GetManyAsync(await GetUsersAsync(student, ct), ct)).Where(u => u.IsActive).Select(u => u.Id)];
}
