using BuildingBlocks;
using BuildingBlocks.Scope;
using Diagnosis.Contracts.CareTeam;
using Identity.Contracts.Users;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>What the caller may do with the IEPs of one student.</summary>
internal enum IepRight
{
    /// <summary>The student does not exist for them (404).</summary>
    None,

    /// <summary>They read; a change is refused (403).</summary>
    Read,

    Change,
}

/// <param name="Student">Null when the caller has no access.</param>
/// <param name="IsOnCareTeam">They read it as a care team member. Not asked for a Supervisor.</param>
/// <param name="ReadsMedications">They read the names and doses of the medications.</param>
internal sealed record StudentIepRights(IepRight Right, StudentSummary? Student, bool IsOnCareTeam = false, bool ReadsMedications = false)
{
    public static readonly StudentIepRights None = new(IepRight.None, null);

    /// <summary>A suggestion waits for a Supervisor, so a care team member may make one.</summary>
    public bool MaySuggest => Right == IepRight.Change || IsOnCareTeam;
}

/// <summary>
/// The one place for who may do what with an IEP, by the branch the student is in now. The Supervisors of that branch and the
/// Head Supervisor change it. The care team members read it while they work as a teacher or specialist there, and so do the
/// Branch Managers and Academic Coordinators of the branch, and the Organization Administrators in every branch. It goes by the
/// staff roles held, as in Diagnosis, never by a permission: everyone else gets nothing, the Platform Administrator and the
/// guardians included. The medications have fewer readers: the Supervisors, the care team members who are specialists in the
/// branch, and its Branch Managers.
/// </summary>
internal sealed class IepAccess(
    IepDbContext db, IStudentDirectory students, ISpecialEducationSupervision supervision, ICareTeamDirectory careTeams, IUserDirectory users,
    IScopeContext scope, ICurrentUser currentUser)
{
    private Guid UserId => currentUser.UserId ?? Guid.Empty;

    public async Task<StudentIepRights> ToStudentAsync(Guid studentId, CancellationToken ct)
    {
        if ((await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return StudentIepRights.None;
        }

        // A deactivated branch is out of reach of its own staff.
        bool inReach = await scope.CanAccessBranchAsync(student.BranchId, null, ct);
        if (inReach && await supervision.CanActAsSupervisorAsync(UserId, student.Id, ct))
        {
            return new StudentIepRights(IepRight.Change, student, ReadsMedications: true);
        }

        // Someone can be a teacher on the care team and hold one of the other roles as well.
        TeacherOrSpecialist? member = inReach ? await OnCareTeamAsync(student, ct) : null;
        bool readsBranch = await ReadsBranchAsync(student.BranchId, ct);
        return member is null && !readsBranch && !(await users.GetOrganizationAdministratorsAsync(ct)).Contains(UserId)
            ? StudentIepRights.None
            : new StudentIepRights(
                IepRight.Read, student, IsOnCareTeam: member is not null,
                ReadsMedications: member is { IsSpecialist: true } || readsBranch && await users.HoldsBranchManagerRoleAsync(UserId, student.BranchId, ct));
    }

    /// <summary>The same for the student of an IEP; none when there is no such IEP.</summary>
    public async Task<StudentIepRights> ToIepAsync(Guid iepId, CancellationToken ct) =>
        await db.Ieps.Where(i => i.Id == iepId).Select(i => (Guid?)i.StudentId).SingleOrDefaultAsync(ct) is Guid studentId
            ? await ToStudentAsync(studentId, ct)
            : StudentIepRights.None;

    /// <summary>As what the caller works in the branch while they are on the care team; null when they are not.</summary>
    private async Task<TeacherOrSpecialist?> OnCareTeamAsync(StudentSummary student, CancellationToken ct) =>
        (await careTeams.GetMembersAsync([student.Id], ct)).Any(m => m.UserId == UserId)
            ? (await users.GetTeachersAndSpecialistsAsync([student.BranchId], [UserId], ct)).SingleOrDefault()
            : null;

    private async Task<bool> ReadsBranchAsync(Guid branchId, CancellationToken ct) =>
        await scope.CanAccessBranchAsync(branchId, StudentsPermissions.StudentsView, ct)
            && (await users.GetManagersAndCoordinatorsOfBranchAsync(branchId, ct)).Contains(UserId);
}
