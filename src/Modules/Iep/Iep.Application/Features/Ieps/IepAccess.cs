using BuildingBlocks;
using BuildingBlocks.Scope;
using Diagnosis.Contracts.CareTeam;
using Identity.Contracts.Users;
using Iep.Domain.Ieps;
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
/// <param name="MemberId">The caller, when they read as a care team member with access; null for everyone else.</param>
internal sealed record StudentIepRights(IepRight Right, StudentSummary? Student, Guid? MemberId = null)
{
    public static readonly StudentIepRights None = new(IepRight.None, null);

    /// <summary>Whoever works on the IEP picks among the objectives that the catalog offers.</summary>
    public bool MayAddObjective => Right == IepRight.Change || MemberId is not null;

    /// <summary>Who wrote a Pending objective changes it too, whoever is responsible for it.</summary>
    public bool MayEdit(IepObjective objective) =>
        Right == IepRight.Change || MemberId is { } member && (objective.ResponsibleId == member || objective.IsPending && objective.AuthorId == member);
}

/// <summary>
/// The one place for who may do what with an IEP, by the branch the student is in now. The Supervisors of that branch and the
/// Head Supervisor change it. The care team members read it while they work as a teacher or specialist there, add objectives to it
/// and change those they are responsible for and the Pending ones they wrote. The Branch Managers and Academic Coordinators of the branch
/// only read it, and so do the Organization Administrators in every branch. It goes by the staff roles held, as in Diagnosis, never by a permission: everyone
/// else gets nothing, the Platform Administrator and the guardians included.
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
        return inReach && await supervision.CanActAsSupervisorAsync(UserId, student.Id, ct) ? new StudentIepRights(IepRight.Change, student)
            : inReach && await IsOnCareTeamAsync(student, ct) ? new StudentIepRights(IepRight.Read, student, UserId)
            : await ReadsBranchAsync(student.BranchId, ct)
                || (await users.GetOrganizationAdministratorsAsync(ct)).Contains(UserId) ? new StudentIepRights(IepRight.Read, student)
            : StudentIepRights.None;
    }

    /// <summary>The same for the student of an IEP; none when there is no such IEP.</summary>
    public async Task<StudentIepRights> ToIepAsync(Guid iepId, CancellationToken ct) =>
        await db.Ieps.Where(i => i.Id == iepId).Select(i => (Guid?)i.StudentId).SingleOrDefaultAsync(ct) is Guid studentId
            ? await ToStudentAsync(studentId, ct)
            : StudentIepRights.None;

    /// <summary>Those of the students whose objectives the caller works on (<see cref="StudentIepRights.MayAddObjective"/>), for a
    /// list.</summary>
    public async Task<IReadOnlyList<StudentSummary>> WorksOnAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        List<StudentSummary> inReach = [];
        foreach (IGrouping<Guid, StudentSummary> branch in (await students.GetAsync(studentIds, ct)).GroupBy(s => s.BranchId))
        {
            if (await scope.CanAccessBranchAsync(branch.Key, null, ct))
            {
                inReach.AddRange(branch);
            }
        }

        if (inReach.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. inReach.Select(s => s.Id)];
        IReadOnlyList<Guid> supervised = await supervision.WhereCanActAsSupervisorAsync(UserId, ids, ct);
        var onTeam = (await careTeams.GetMembersAsync(ids, ct)).Where(m => m.UserId == UserId).Select(m => m.StudentId).ToHashSet();
        var worksIn = (await users.GetTeachersAndSpecialistsAsync(inReach.Select(s => s.BranchId).Distinct(), [UserId], ct)).Select(w => w.BranchId).ToHashSet();
        return inReach.FindAll(s => supervised.Contains(s.Id) || onTeam.Contains(s.Id) && worksIn.Contains(s.BranchId));
    }

    private async Task<bool> IsOnCareTeamAsync(StudentSummary student, CancellationToken ct) =>
        (await careTeams.GetMembersAsync([student.Id], ct)).Any(m => m.UserId == UserId)
            && (await users.GetTeachersAndSpecialistsAsync([student.BranchId], [UserId], ct)).Count > 0;

    private async Task<bool> ReadsBranchAsync(Guid branchId, CancellationToken ct) =>
        await scope.CanAccessBranchAsync(branchId, StudentsPermissions.StudentsView, ct)
            && (await users.GetManagersAndCoordinatorsOfBranchAsync(branchId, ct)).Contains(UserId);
}
