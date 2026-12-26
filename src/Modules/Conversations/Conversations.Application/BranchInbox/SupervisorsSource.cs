using BuildingBlocks;
using BuildingBlocks.Scope;
using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using Identity.Contracts.Users;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The Supervisors of the branch the student is in now, and the Head Supervisor.</summary>
internal sealed class SupervisorsSource(
    ISpecialEducationSupervision supervision, IStudentDirectory students, IUserDirectory users, IScopeContext scope,
    ICurrentUser currentUser) : IParticipantSource
{
    public string Key => ParticipantSources.Supervisors;

    public string AuthorRole => "Supervisor";

    // The scope check keeps this in step with the branch inbox and the student's file: a closed branch, for example,
    // is out of reach of its Supervisors.
    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me
        && await supervision.CanActAsSupervisorAsync(me, studentId, ct)
        && (await students.GetAsync([studentId], ct)).SingleOrDefault() is { } student
        && await scope.CanAccessBranchAsync(student.BranchId, StudentsPermissions.StudentsView, ct);

    /// <summary>The Head Supervisor, where they take part.</summary>
    public async Task<bool> MayActOnHistoryAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me
        && await users.GetSpecialEducationScopeAsync(me, ct) is { IsHeadSupervisor: true }
        && await IncludesCallerAsync(studentId, ct);

    /// <summary>Always: a branch they cannot write in is out of their reach.</summary>
    public Task<Result> MayWriteAsync(Guid studentId, CancellationToken ct) => Task.FromResult(Result.Success());

    public async Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct) =>
        [.. await users.GetSupervisorsOfBranchAsync(student.BranchId, ct), .. await users.GetHeadSupervisorsAsync(ct)];

    /// <summary>The Supervisors of the branch. The Head Supervisor takes part in every branch and is told of
    /// replies only.</summary>
    public async Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) =>
        await users.GetSupervisorsOfBranchAsync(student.BranchId, ct);

    public async Task<IReadOnlyCollection<Guid>> GetUsersToTellOfRepliesAsync(CancellationToken ct) => await users.GetHeadSupervisorsAsync(ct);
}
