using BuildingBlocks;
using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The guardians with access to the student, while the student is one of the children they see.</summary>
internal sealed class GuardiansSource(IStudentDirectory students, ICurrentUser currentUser) : IPresenceSource
{
    public string Key => ParticipantSources.Guardians;

    public string AuthorRole => "Guardian";

    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && (await students.GetChildrenAsync(me, ct)).Contains(studentId);

    public Task<IReadOnlySet<Guid>> GetStudentsAsync(Guid userId, CancellationToken ct) => students.GetChildrenAsync(userId, ct);

    public Task<IReadOnlySet<Guid>> GetPeopleAmongAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) => students.GetGuardiansAmongAsync(userIds, ct);

    public async Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct) =>
        await students.GetGuardiansSeeingAsync(student.Id, ct);

    public Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) => GetUsersAsync(student, ct);
}
