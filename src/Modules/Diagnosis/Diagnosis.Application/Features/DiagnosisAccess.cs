using BuildingBlocks;
using BuildingBlocks.Scope;
using Diagnosis.Contracts;
using Identity.Contracts.Users;
using Students.Contracts;

namespace Diagnosis.Application.Features;

/// <summary>
/// The one place for the Diagnosis access rules. A Supervisor acts on the students of their branches, a Head Supervisor
/// on every student; both by the student's branch now. Outside that a record does not exist for the caller (404).
/// </summary>
internal sealed class DiagnosisAccess(
    IStudentDirectory students, ISpecialEducationSupervision supervision, IUserDirectory users, IScopeContext scope, ICurrentUser currentUser)
{
    public Guid UserId => currentUser.UserId ?? Guid.Empty;

    /// <summary>The student, when the caller may send a referral for them; whether they can open the student's file
    /// does not matter.</summary>
    public async Task<StudentSummary?> StudentToReferAsync(Guid studentId, CancellationToken ct) =>
        (await students.GetAsync([studentId], ct)).SingleOrDefault() is { } student
            && await scope.CanAccessBranchAsync(student.BranchId, DiagnosisPermissions.ReferralsSend, ct) ? student : null;

    /// <summary>Whether the caller acts as Supervisor for the student, in a branch they may work in.</summary>
    public async Task<bool> SupervisesAsync(Guid studentId, CancellationToken ct) =>
        await supervision.CanActAsSupervisorAsync(UserId, studentId, ct)
            && (await students.GetAsync([studentId], ct)).SingleOrDefault() is { } student
            && await scope.CanAccessBranchAsync(student.BranchId, null, ct);

    /// <summary>Those of <paramref name="studentIds"/> the caller supervises, optionally in one branch only.</summary>
    public async Task<IReadOnlyList<Guid>> SupervisedAsync(IReadOnlyCollection<Guid> studentIds, Guid? branchId, CancellationToken ct)
    {
        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(UserId, ct);
        if (studentIds.Count == 0 || !held.IsHeadSupervisor && held.SupervisorBranchIds.Count == 0)
        {
            return [];
        }

        List<Guid> supervised = [];
        foreach (IGrouping<Guid, StudentSummary> branch in (await students.GetAsync(studentIds, ct)).GroupBy(s => s.BranchId))
        {
            if ((branchId is null || branchId == branch.Key)
                && (held.IsHeadSupervisor || held.SupervisorBranchIds.Contains(branch.Key))
                && await scope.CanAccessBranchAsync(branch.Key, null, ct))
            {
                supervised.AddRange(branch.Select(s => s.Id));
            }
        }

        return supervised;
    }
}
