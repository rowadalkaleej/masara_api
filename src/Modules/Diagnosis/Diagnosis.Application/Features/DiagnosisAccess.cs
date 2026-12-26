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

/// <summary>What the caller may do with the medical diagnoses of one student. <see cref="MayAdd"/>: add a record, and attach
/// a file to one. <see cref="MayOpenFiles"/>: list and open the files.</summary>
internal sealed record MedicalRights(StudentAccess Access, bool MayAdd, bool MayOpenFiles);

/// <summary>What the caller may do with the diagnosis sections of one student, whatever state they are in.</summary>
internal sealed record SectionRights(Guid UserId, StudentAccess Access, bool IsOnCareTeam, bool MayEditItems, bool MayOpenFiles)
{
    public bool IsSupervisor => Access == StudentAccess.Change;

    /// <summary>A Supervisor fills and signs any section of the student, anyone else the ones given to them while they are on
    /// the care team.</summary>
    public bool MayFill(Guid? assigneeId) => IsSupervisor || IsOnCareTeam && assigneeId == UserId;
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
            : (await ReadersAsync([studentId], null, ct)).Count > 0 ? StudentAccess.Read
            : StudentAccess.None;

    /// <summary>
    /// The same access, with what else it allows on the medical diagnoses. The Supervisors and the care team members who are
    /// specialists add a record and attach files; nobody but a Supervisor changes a record. The files are listed and opened by
    /// those two, the Branch Managers and the Organization Administrators: not by the Academic Coordinators, nor by a care
    /// team member who is a teacher.
    /// </summary>
    public async Task<MedicalRights> ToMedicalDiagnosesAsync(Guid studentId, CancellationToken ct)
    {
        if (await SupervisesAsync(studentId, ct))
        {
            return new MedicalRights(StudentAccess.Change, MayAdd: true, MayOpenFiles: true);
        }

        if (!(await ReadersAsync([studentId], null, ct)).TryGetValue(studentId, out Reader? reader))
        {
            return new MedicalRights(StudentAccess.None, MayAdd: false, MayOpenFiles: false);
        }

        // A teacher on the care team may hold one of the other roles as well.
        bool mayOpenFiles = reader.As is ReadsAs.CareTeamSpecialist or ReadsAs.OrganizationAdministrator
            || (await ManagedBranchesAsync(ct)).Contains(reader.BranchId)
            || reader.As == ReadsAs.CareTeamTeacher && await IsOrganizationAdministratorAsync(ct);
        return new MedicalRights(StudentAccess.Read, MayAdd: reader.As == ReadsAs.CareTeamSpecialist, MayOpenFiles: mayOpenFiles);
    }

    /// <summary>The same access, with what else it allows on the diagnosis sections. The outside report of a section is opened
    /// by those who open the medical files, and by whoever fills the section.</summary>
    public async Task<SectionRights> ToSectionsAsync(Guid studentId, CancellationToken ct)
    {
        MedicalRights medical = await ToMedicalDiagnosesAsync(studentId, ct);
        if (medical.Access == StudentAccess.None || (await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return new SectionRights(UserId, StudentAccess.None, IsOnCareTeam: false, MayEditItems: false, MayOpenFiles: false);
        }

        return new SectionRights(
            UserId, medical.Access, (await CareTeamsOfCallerAsync([student], ct)).ContainsKey(studentId),
            await scope.CanAccessBranchAsync(student.BranchId, DiagnosisPermissions.ItemsEdit, ct), medical.MayOpenFiles);
    }

    /// <summary>Those of the pairs where the user is on the care team of the student now. As for the caller, being on it counts
    /// while they work as a teacher or specialist in the branch the student is in.</summary>
    public async Task<IReadOnlySet<(Guid Student, Guid User)>> OnCareTeamsAsync(IReadOnlyCollection<(Guid Student, Guid User)> asked, CancellationToken ct)
    {
        if (asked.Count == 0)
        {
            return new HashSet<(Guid, Guid)>();
        }

        Guid[] studentIds = [.. asked.Select(a => a.Student).Distinct()];
        Guid[] userIds = [.. asked.Select(a => a.User).Distinct()];
        var members = await db.CareTeamMembers.AsNoTracking()
            .Where(m => m.RemovedAt == null && studentIds.Contains(m.StudentId) && userIds.Contains(m.UserId))
            .Select(m => new { m.StudentId, m.UserId }).ToListAsync(ct);
        var branches = (await students.GetAsync(studentIds, ct)).ToDictionary(s => s.Id, s => s.BranchId);
        HashSet<(Guid Branch, Guid User)> working =
            [.. (await users.GetTeachersAndSpecialistsAsync(branches.Values.Distinct(), userIds, ct)).Select(w => (w.BranchId, w.UserId))];
        return members.Where(m => working.Contains((branches[m.StudentId], m.UserId))).Select(m => (m.StudentId, m.UserId)).ToHashSet();
    }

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
    public async Task<IReadOnlyDictionary<Guid, TeacherOrSpecialist>> CareTeamsOfCallerAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct) =>
        await CareTeamsOfCallerAsync(await students.GetAsync(studentIds, ct), ct);

    private async Task<IReadOnlyDictionary<Guid, TeacherOrSpecialist>> CareTeamsOfCallerAsync(IReadOnlyCollection<StudentSummary> asked, CancellationToken ct)
    {
        Guid me = UserId;
        Guid[] ids = [.. asked.Select(s => s.Id)];
        List<Guid> on = ids.Length == 0 ? [] : await db.CareTeamMembers.AsNoTracking()
            .Where(m => m.UserId == me && m.RemovedAt == null && ids.Contains(m.StudentId)).Select(m => m.StudentId).ToListAsync(ct);
        if (on.Count == 0)
        {
            return new Dictionary<Guid, TeacherOrSpecialist>();
        }

        StudentSummary[] mine = [.. asked.Where(s => on.Contains(s.Id))];
        var work = (await users.GetTeachersAndSpecialistsAsync(await InReachAsync(mine.Select(s => s.BranchId), ct), [me], ct)).ToDictionary(w => w.BranchId);
        return mine.Where(s => work.ContainsKey(s.BranchId)).ToDictionary(s => s.Id, s => work[s.BranchId]);
    }

    /// <summary>Those of <paramref name="studentIds"/> whose diagnosis the caller reads, optionally in one branch only.</summary>
    public async Task<IReadOnlySet<Guid>> ReadableAsync(IReadOnlyCollection<Guid> studentIds, Guid? branchId, CancellationToken ct) =>
        new HashSet<Guid>([.. await SupervisedAsync(studentIds, branchId, ct), .. (await ReadersAsync(studentIds, branchId, ct)).Keys]);

    /// <summary>What lets a caller read who is not there as Supervisor: the first that applies, in this order.</summary>
    private enum ReadsAs
    {
        CareTeamSpecialist,
        CareTeamTeacher,
        OrganizationAdministrator,

        /// <summary>A Branch Manager or an Academic Coordinator.</summary>
        StaffOfBranch,
    }

    private sealed record Reader(ReadsAs As, Guid BranchId);

    /// <summary>The students the caller reads without being their Supervisor, and as what.</summary>
    private async Task<IReadOnlyDictionary<Guid, Reader>> ReadersAsync(IReadOnlyCollection<Guid> studentIds, Guid? branchId, CancellationToken ct)
    {
        StudentSummary[] asked = [.. (await students.GetAsync(studentIds, ct)).Where(s => branchId is null || s.BranchId == branchId)];
        var readers = (await CareTeamsOfCallerAsync(asked, ct)).ToDictionary(
            on => on.Key, on => new Reader(on.Value.IsSpecialist ? ReadsAs.CareTeamSpecialist : ReadsAs.CareTeamTeacher, on.Value.BranchId));
        StudentSummary[] others = [.. asked.Where(s => !readers.ContainsKey(s.Id))];
        if (others.Length == 0)
        {
            return readers;
        }

        // The Organization Administrators read a deactivated branch too; for its own readers it is out of reach.
        bool administrator = await IsOrganizationAdministratorAsync(ct);
        foreach (IGrouping<Guid, StudentSummary> branch in others.GroupBy(s => s.BranchId))
        {
            if (administrator || await ReadsBranchAsync(branch.Key, ct))
            {
                Reader reader = new(administrator ? ReadsAs.OrganizationAdministrator : ReadsAs.StaffOfBranch, branch.Key);
                foreach (StudentSummary student in branch)
                {
                    readers.Add(student.Id, reader);
                }
            }
        }

        return readers;
    }

    private async Task<bool> IsOrganizationAdministratorAsync(CancellationToken ct) =>
        (await users.GetOrganizationAdministratorsAsync(ct)).Contains(UserId);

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

    /// <summary>Whether the student is the caller's own child, by the rule of the parent area. It opens nothing else here.</summary>
    public async Task<bool> IsOwnChildAsync(Guid studentId, CancellationToken ct) => (await OwnChildrenAsync(ct)).Contains(studentId);

    public Task<IReadOnlySet<Guid>> OwnChildrenAsync(CancellationToken ct) => students.GetChildrenAsync(UserId, ct);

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
