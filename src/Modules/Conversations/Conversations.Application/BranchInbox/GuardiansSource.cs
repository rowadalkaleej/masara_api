using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Identity.Contracts.Users;
using Organization.Contracts.Directory;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The guardians with access to the student, while the student is one of the children they see. Once the student has
/// left the school they still read. While the student is suspended they are nobody. While the Guardian portal is closed nobody takes part as
/// a guardian: whoever is staff too does so as staff.</summary>
internal sealed class GuardiansSource(
    IStudentDirectory students, IUserDirectory users, IBranchDirectory branches, PortalReads portal, ICurrentUser currentUser) : IPresenceSource
{
    public string Key => ParticipantSources.Guardians;

    public string AuthorRole => "Guardian";

    public bool AreGuardians => true;

    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await students.GetChildrenAsync(me, ct)).Contains(studentId) && !await portal.IsClosedAsync(ct);

    public async Task<bool> StillReadsAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await students.GetStudentsWithAccessAsync(me, ct)).Contains(studentId) && !await portal.IsClosedAsync(ct);

    /// <summary>Not while the student's branch is deactivated: no Supervisor reaches it, the Head Supervisor included, so
    /// nobody could answer.</summary>
    public async Task<Result> MayWriteAsync(Guid studentId, CancellationToken ct)
    {
        StudentSummary student = (await students.GetAsync([studentId], ct)).Single();
        return await branches.GetAsync(student.BranchId, ct) is { IsActive: true } ? Result.Success() : ConversationsErrors.BranchInactive;
    }

    public Task<IReadOnlySet<Guid>> GetStudentsAsync(Guid userId, CancellationToken ct) => students.GetChildrenAsync(userId, ct);

    public Task<IReadOnlySet<Guid>> GetPeopleAmongAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) => students.GetGuardiansAmongAsync(userIds, ct);

    /// <summary>Also those who only read since the student left.</summary>
    public async Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct) =>
        await students.GetGuardianUsersAsync(student.Id, ct);

    /// <summary>Those whose account is active: a deactivated one keeps its link to the student. Nobody once the student has
    /// left.</summary>
    public async Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) =>
        [.. (await users.GetManyAsync(await students.GetGuardiansSeeingAsync(student.Id, ct), ct)).Where(u => u.IsActive).Select(u => u.Id)];
}
