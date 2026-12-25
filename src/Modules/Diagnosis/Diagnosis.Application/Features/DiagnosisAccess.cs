using BuildingBlocks;
using BuildingBlocks.Scope;
using Diagnosis.Contracts;
using Identity.Contracts.Users;
using Students.Contracts;

namespace Diagnosis.Application.Features;

/// <summary>What the caller may do with the diagnosis of one student.</summary>
internal enum StudentAccess
{
    /// <summary>The student does not exist for them (404).</summary>
    None,

    /// <summary>They read it; a change is refused (403).</summary>
    Read,

    Change,
}

/// <summary>
/// The one place for the Diagnosis access rules. A Supervisor acts on the students of their branches, a Head Supervisor
/// on every student; both by the student's branch now. Outside that a record does not exist for the caller (404).
/// </summary>
internal sealed class DiagnosisAccess(
    IStudentDirectory students, ISpecialEducationSupervision supervision, IUserDirectory users, IScopeContext scope, ICurrentUser currentUser)
{
    public Guid UserId => currentUser.UserId ?? Guid.Empty;

    /// <summary>
    /// The medical diagnoses and the student-level facts. The Supervisors change them. The Branch Managers and Academic
    /// Coordinators of the student's branch read them, and the Organization Administrators those of every branch. It goes by
    /// the staff roles held, as in Conversations, never by a permission: so the Platform Administrator, and a guardian who
    /// is also staff elsewhere, get nothing from what their other roles allow.
    /// </summary>
    public async Task<StudentAccess> ToStudentAsync(Guid studentId, CancellationToken ct)
    {
        if (await SupervisesAsync(studentId, ct))
        {
            return StudentAccess.Change;
        }

        if ((await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return StudentAccess.None;
        }

        // The Organization Administrators read a deactivated branch too; for its own readers it is out of reach.
        bool readsAll = (await users.GetOrganizationAdministratorsAsync(ct)).Contains(UserId);
        return readsAll || await ReadsBranchAsync(student.BranchId, ct) ? StudentAccess.Read : StudentAccess.None;
    }

    /// <summary>Whether the caller may add a medical diagnosis of the student and attach files to one: the Supervisors.</summary>
    public Task<bool> MayAddAsync(Guid studentId, CancellationToken ct) => SupervisesAsync(studentId, ct);

    /// <summary>Whether the caller may list and open the student's medical files: the Supervisors, and of the others who read
    /// the diagnosis the Branch Managers and the Organization Administrators, not the Academic Coordinators.</summary>
    public async Task<bool> MayOpenFilesAsync(Guid studentId, CancellationToken ct) => await ToStudentAsync(studentId, ct) switch
    {
        StudentAccess.Change => true,
        StudentAccess.Read => (await users.GetOrganizationAdministratorsAsync(ct)).Contains(UserId)
            || await users.HoldsBranchManagerRoleAsync(UserId, (await students.GetAsync([studentId], ct)).Single().BranchId, ct),
        _ => false,
    };

    private async Task<bool> ReadsBranchAsync(Guid branchId, CancellationToken ct) =>
        await scope.CanAccessBranchAsync(branchId, StudentsPermissions.StudentsView, ct)
            && (await users.GetManagersAndCoordinatorsOfBranchAsync(branchId, ct)).Contains(UserId);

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
        IReadOnlyList<Guid> actsOn = await supervision.WhereCanActAsSupervisorAsync(UserId, studentIds, ct);
        if (actsOn.Count == 0)
        {
            return [];
        }

        List<Guid> supervised = [];
        foreach (IGrouping<Guid, StudentSummary> branch in (await students.GetAsync(actsOn, ct)).GroupBy(s => s.BranchId))
        {
            if ((branchId is null || branchId == branch.Key) && await scope.CanAccessBranchAsync(branch.Key, null, ct))
            {
                supervised.AddRange(branch.Select(s => s.Id));
            }
        }

        return supervised;
    }
}
