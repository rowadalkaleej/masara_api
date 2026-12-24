using BuildingBlocks;
using BuildingBlocks.Scope;
using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using Identity.Contracts.Users;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The Branch Managers and Academic Coordinators of the branch the student is in now.</summary>
internal sealed class BranchReadersSource(IStudentDirectory students, IUserDirectory users, IScopeContext scope, ICurrentUser currentUser)
    : IParticipantSource
{
    public string Key => ParticipantSources.BranchReaders;

    public string AuthorRole => "BranchReader";

    // The scope check keeps this in step with the branch inbox, as for the Supervisors: a closed branch is out of reach.
    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me
        && (await students.GetAsync([studentId], ct)).SingleOrDefault() is { } student
        && await scope.CanAccessBranchAsync(student.BranchId, StudentsPermissions.StudentsView, ct)
        && (await GetUsersAsync(student, ct)).Contains(me);

    /// <summary>Nothing about the student stands in the way; that they only read is on the participant.</summary>
    public Task<Result> MayWriteAsync(Guid studentId, CancellationToken ct) => Task.FromResult(Result.Success());

    public async Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct) =>
        await users.GetManagersAndCoordinatorsOfBranchAsync(student.BranchId, ct);

    /// <summary>Nobody: they look when they want to.</summary>
    public Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) =>
        Task.FromResult<IReadOnlyCollection<Guid>>([]);
}
