using BuildingBlocks;
using BuildingBlocks.Scope;
using Diagnosis.Contracts;
using Diagnosis.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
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

/// <summary>Whom the caller may add to a student's care team.</summary>
internal enum CareTeamAdding
{
    Nobody,

    /// <summary>Only those who hold a required specialization of the student.</summary>
    Matching,

    /// <summary>Any teacher or specialist of the student's branch.</summary>
    Anyone,
}

/// <summary>
/// The one place for the Diagnosis access rules. A Supervisor acts on the students of their branches, a Head Supervisor
/// on every student; both by the student's branch now. A care team member reads their students. Outside that a record does
/// not exist for the caller (404).
/// </summary>
internal sealed class DiagnosisAccess(
    DiagnosisDbContext db, IStudentDirectory students, ISpecialEducationSupervision supervision, IUserDirectory users, IScopeContext scope,
    ICurrentUser currentUser)
{
    public Guid UserId => currentUser.UserId ?? Guid.Empty;

    /// <summary>
    /// Everything of the student's diagnosis. The Supervisors change it. The care team members read it, and so do the Branch
    /// Managers and Academic Coordinators of the student's branch, and the Organization Administrators in every branch. It
    /// goes by the staff roles held, as in Conversations, never by a permission: so the Platform Administrator, and a
    /// guardian who is also staff elsewhere, get nothing from what their other roles allow.
    /// </summary>
    public async Task<StudentAccess> ToStudentAsync(Guid studentId, CancellationToken ct) =>
        await SupervisesAsync(studentId, ct) ? StudentAccess.Change
            : (await OnlyReadableAsync([studentId], null, ct)).Count > 0 ? StudentAccess.Read
            : StudentAccess.None;

    /// <summary>Whether the caller, whose access to the student is known, adds a medical diagnosis: a Supervisor, and a care
    /// team member who is a specialist. Nobody but a Supervisor changes one.</summary>
    public async Task<bool> AddsMedicalDiagnosesAsync(Guid studentId, StudentAccess access, CancellationToken ct) =>
        access == StudentAccess.Change || (await CareTeamsOfCallerAsync([studentId], ct)).GetValueOrDefault(studentId) is { IsSpecialist: true };

    /// <summary>Whom the caller, whose access to the student is known, adds to the care team of a student in the branch.</summary>
    public async Task<CareTeamAdding> CareTeamAddingAsync(Guid branchId, StudentAccess access, CancellationToken ct) =>
        access == StudentAccess.Change ? CareTeamAdding.Anyone
            : (await ManagedBranchesAsync(ct)).Contains(branchId) ? CareTeamAdding.Matching
            : CareTeamAdding.Nobody;

    /// <summary>The branches the caller is the Branch Manager of and may work in.</summary>
    public async Task<IReadOnlySet<Guid>> ManagedBranchesAsync(CancellationToken ct) =>
        await InReachAsync(await users.GetBranchesManagedByAsync(UserId, ct), ct);

    /// <summary>
    /// Those of <paramref name="studentIds"/> whose care team the caller is on, with what they are in the student's branch.
    /// Being on it counts while they still work as a teacher or specialist in the branch the student is in now.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, TeacherOrSpecialist>> CareTeamsOfCallerAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        Guid me = UserId;
        List<Guid> on = await db.CareTeamMembers.AsNoTracking()
            .Where(m => m.UserId == me && m.RemovedAt == null && studentIds.Contains(m.StudentId)).Select(m => m.StudentId).ToListAsync(ct);
        if (on.Count == 0)
        {
            return new Dictionary<Guid, TeacherOrSpecialist>();
        }

        IReadOnlyList<StudentSummary> mine = await students.GetAsync(on, ct);
        var work = (await users.GetTeachersAndSpecialistsAsync(await InReachAsync(mine.Select(s => s.BranchId), ct), [me], ct)).ToDictionary(w => w.BranchId);
        return mine.Where(s => work.ContainsKey(s.BranchId)).ToDictionary(s => s.Id, s => work[s.BranchId]);
    }

    /// <summary>Those of <paramref name="studentIds"/> whose diagnosis the caller reads, optionally in one branch only.</summary>
    public async Task<IReadOnlySet<Guid>> ReadableAsync(IReadOnlyCollection<Guid> studentIds, Guid? branchId, CancellationToken ct) =>
        new HashSet<Guid>([.. await SupervisedAsync(studentIds, branchId, ct), .. await OnlyReadableAsync(studentIds, branchId, ct)]);

    /// <summary>The readers who are not there as Supervisor.</summary>
    private async Task<IReadOnlyList<Guid>> OnlyReadableAsync(IReadOnlyCollection<Guid> studentIds, Guid? branchId, CancellationToken ct)
    {
        StudentSummary[] asked = [.. (await students.GetAsync(studentIds, ct)).Where(s => branchId is null || s.BranchId == branchId)];
        if (asked.Length == 0)
        {
            return [];
        }

        // The Organization Administrators read a deactivated branch too; for its own readers it is out of reach.
        if ((await users.GetOrganizationAdministratorsAsync(ct)).Contains(UserId))
        {
            return [.. asked.Select(s => s.Id)];
        }

        HashSet<Guid> readable = [.. (await CareTeamsOfCallerAsync([.. asked.Select(s => s.Id)], ct)).Keys];
        foreach (IGrouping<Guid, StudentSummary> branch in asked.GroupBy(s => s.BranchId))
        {
            if (await ReadsBranchAsync(branch.Key, ct))
            {
                readable.UnionWith(branch.Select(s => s.Id));
            }
        }

        return [.. readable];
    }

    private async Task<bool> ReadsBranchAsync(Guid branchId, CancellationToken ct) =>
        await scope.CanAccessBranchAsync(branchId, StudentsPermissions.StudentsView, ct)
            && (await users.GetManagersAndCoordinatorsOfBranchAsync(branchId, ct)).Contains(UserId);

    /// <summary>Those of the branches the caller may work in.</summary>
    private async Task<HashSet<Guid>> InReachAsync(IEnumerable<Guid> branchIds, CancellationToken ct)
    {
        HashSet<Guid> inReach = [];
        foreach (Guid branch in branchIds.Distinct())
        {
            if (await scope.CanAccessBranchAsync(branch, null, ct))
            {
                inReach.Add(branch);
            }
        }

        return inReach;
    }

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
