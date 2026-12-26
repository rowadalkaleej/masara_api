using BuildingBlocks;
using BuildingBlocks.Scope;
using Diagnosis.Contracts;
using Diagnosis.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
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
/// <param name="IsOnCareTeam">Not asked for a Supervisor, who may do everything.</param>
internal sealed record MedicalRights(StudentAccess Access, bool IsOnCareTeam, bool MayAdd, bool MayOpenFiles)
{
    public static readonly MedicalRights None = new(StudentAccess.None, IsOnCareTeam: false, MayAdd: false, MayOpenFiles: false);
}

/// <summary>Which diagnosis sections of one student the caller may fill, whatever state they are in.</summary>
/// <param name="IsOnCareTeam">Not asked for a Supervisor, who fills them all.</param>
internal record FillRights(Guid UserId, StudentAccess Access, bool IsOnCareTeam)
{
    public bool IsSupervisor => Access == StudentAccess.Change;

    /// <summary>A Supervisor fills and signs any section of the student, anyone else the ones given to them while they are on
    /// the care team.</summary>
    public bool MayFill(Guid? assigneeId) => IsSupervisor || IsOnCareTeam && assigneeId == UserId;
}

/// <summary>Everything a reader of the student may do with the diagnosis sections.</summary>
/// <param name="Student">As read for this, for what else is asked about the student.</param>
internal sealed record SectionRights(Guid UserId, StudentAccess Access, bool IsOnCareTeam, StudentSummary Student, bool MayEditItems, bool MayOpenFiles)
    : FillRights(UserId, Access, IsOnCareTeam);

/// <summary>Those the caller supervises, and those whose diagnosis they read, which has the supervised ones too.</summary>
internal sealed record ReadableStudents(IReadOnlySet<Guid> Supervised, IReadOnlySet<Guid> Readable);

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
        await FindStudentAsync(studentId, ct) is not { } student ? StudentAccess.None
            : await SupervisesAsync(student, ct) ? StudentAccess.Change
            : (await ReadersAsync([student], ct)).Count > 0 ? StudentAccess.Read
            : StudentAccess.None;

    /// <summary>Whether someone other than the caller reads the student's diagnosis now, by the same rule.</summary>
    public async Task<bool> ReadsAsync(Guid userId, StudentSummary student, CancellationToken ct) =>
        await supervision.CanActAsSupervisorAsync(userId, student.Id, ct)
            || (await OnCareTeamsAsync([(student.Id, userId)], [student], ct)).Count > 0
            || (await users.GetManagersAndCoordinatorsOfBranchAsync(student.BranchId, ct)).Contains(userId)
                && (await users.FilterBranchHoldersAsync(student.BranchId, [StudentsPermissions.StudentsView], [userId], ct)).Count > 0
            || (await users.GetOrganizationAdministratorsAsync(ct)).Contains(userId);

    /// <summary>For what only a Supervisor of the student does: why the caller is refused, null when they are not.</summary>
    /// <param name="notFound">For someone who does not read the student's diagnosis.</param>
    /// <param name="supervisorOnly">For the other readers.</param>
    public async Task<Error?> RefusalAsync(Guid studentId, Error notFound, Error supervisorOnly, CancellationToken ct) =>
        await ToStudentAsync(studentId, ct) switch
        {
            StudentAccess.Change => null,
            StudentAccess.Read => supervisorOnly,
            _ => notFound,
        };

    /// <summary>
    /// The same access, with what else it allows on the medical diagnoses. The Supervisors and the care team members who are
    /// specialists add a record and attach files; nobody but a Supervisor changes a record. The files are listed and opened by
    /// those two, the Branch Managers and the Organization Administrators: not by the Academic Coordinators, nor by a care
    /// team member who is a teacher.
    /// </summary>
    public async Task<MedicalRights> ToMedicalDiagnosesAsync(Guid studentId, CancellationToken ct) =>
        await FindStudentAsync(studentId, ct) is { } student ? await ToMedicalDiagnosesAsync(student, ct) : MedicalRights.None;

    private async Task<MedicalRights> ToMedicalDiagnosesAsync(StudentSummary student, CancellationToken ct)
    {
        if (await SupervisesAsync(student, ct))
        {
            return new MedicalRights(StudentAccess.Change, IsOnCareTeam: false, MayAdd: true, MayOpenFiles: true);
        }

        if (!(await ReadersAsync([student], ct)).TryGetValue(student.Id, out Reader? reader))
        {
            return MedicalRights.None;
        }

        // A teacher on the care team may hold one of the other roles as well.
        bool mayOpenFiles = reader.As is ReadsAs.CareTeamSpecialist or ReadsAs.OrganizationAdministrator
            || (await ManagedBranchesAsync(ct)).Contains(reader.BranchId)
            || reader.As == ReadsAs.CareTeamTeacher && await IsOrganizationAdministratorAsync(ct);
        return new MedicalRights(
            StudentAccess.Read, IsOnCareTeam: reader.As is ReadsAs.CareTeamSpecialist or ReadsAs.CareTeamTeacher,
            MayAdd: reader.As == ReadsAs.CareTeamSpecialist, MayOpenFiles: mayOpenFiles);
    }

    /// <summary>The same access, with what else it allows on the diagnosis sections. The outside report of a section is opened
    /// by those who open the medical files, and by whoever fills the section. Null for someone without access.</summary>
    public async Task<SectionRights?> ToSectionsAsync(Guid studentId, CancellationToken ct) =>
        await FindStudentAsync(studentId, ct) is { } student && await ToMedicalDiagnosesAsync(student, ct) is { Access: not StudentAccess.None } medical
            ? new SectionRights(
                UserId, medical.Access, medical.IsOnCareTeam, student,
                await scope.CanAccessBranchAsync(student.BranchId, DiagnosisPermissions.ItemsEdit, ct), medical.MayOpenFiles)
            : null;

    /// <summary>Which sections the caller, whose access to the student is known, may fill.</summary>
    public async Task<FillRights> ToFillAsync(Guid studentId, StudentAccess may, CancellationToken ct) => new(
        UserId, may, may == StudentAccess.Read && (await CareTeamsOfCallerAsync(await students.GetAsync([studentId], ct), ct)).Count > 0);

    /// <summary>Those of the pairs where the user is on the care team of the student now. As for the caller, being on it counts
    /// while they work as a teacher or specialist in the branch the student is in.</summary>
    public async Task<IReadOnlySet<(Guid Student, Guid User)>> OnCareTeamsAsync(IReadOnlyCollection<(Guid Student, Guid User)> asked, CancellationToken ct) =>
        asked.Count == 0 ? new HashSet<(Guid, Guid)>() : await OnCareTeamsAsync(asked, await students.GetAsync(asked.Select(a => a.Student), ct), ct);

    /// <param name="known">At least the students of the pairs.</param>
    public async Task<IReadOnlySet<(Guid Student, Guid User)>> OnCareTeamsAsync(
        IReadOnlyCollection<(Guid Student, Guid User)> asked, IReadOnlyCollection<StudentSummary> known, CancellationToken ct)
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
        var branches = known.ToDictionary(s => s.Id, s => s.BranchId);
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
    /// Those of the students whose care team the caller is on, with what they are in the student's branch.
    /// Being on it counts while they still work as a teacher or specialist in the branch the student is in now.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, TeacherOrSpecialist>> CareTeamsOfCallerAsync(IReadOnlyCollection<StudentSummary> asked, CancellationToken ct)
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

    /// <summary>Those of the students whose diagnosis the caller reads.</summary>
    public async Task<ReadableStudents> ReadableAsync(IReadOnlyCollection<StudentSummary> asked, CancellationToken ct)
    {
        IReadOnlyList<Guid> actsOn = await supervision.WhereCanActAsSupervisorAsync(UserId, [.. asked.Select(s => s.Id)], ct);
        var supervised = (await InReachAsync(asked.Where(s => actsOn.Contains(s.Id)), ct)).Select(s => s.Id).ToHashSet();
        IReadOnlyDictionary<Guid, Reader> readers = await ReadersAsync([.. asked.Where(s => !supervised.Contains(s.Id))], ct);
        return new ReadableStudents(supervised, supervised.Concat(readers.Keys).ToHashSet());
    }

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
    private async Task<IReadOnlyDictionary<Guid, Reader>> ReadersAsync(IReadOnlyCollection<StudentSummary> asked, CancellationToken ct)
    {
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

    /// <summary>Those of the students in such a branch.</summary>
    private async Task<IReadOnlyList<StudentSummary>> InReachAsync(IEnumerable<StudentSummary> asked, CancellationToken ct)
    {
        StudentSummary[] all = [.. asked];
        HashSet<Guid> branches = await InReachAsync(all.Select(s => s.BranchId), ct);
        return [.. all.Where(s => branches.Contains(s.BranchId))];
    }

    private async Task<StudentSummary?> FindStudentAsync(Guid studentId, CancellationToken ct) => (await students.GetAsync([studentId], ct)).SingleOrDefault();

    /// <summary>The student, when the caller may send a referral for them; whether they can open the student's file
    /// does not matter.</summary>
    public async Task<StudentSummary?> StudentToReferAsync(Guid studentId, CancellationToken ct) =>
        await FindStudentAsync(studentId, ct) is { } student
            && await scope.CanAccessBranchAsync(student.BranchId, DiagnosisPermissions.ReferralsSend, ct) ? student : null;

    /// <summary>Whether the student is the caller's own child, by the rule of the parent area. It opens nothing else here.</summary>
    public async Task<bool> IsOwnChildAsync(Guid studentId, CancellationToken ct) => (await OwnChildrenAsync(ct)).Contains(studentId);

    public Task<IReadOnlySet<Guid>> OwnChildrenAsync(CancellationToken ct) => students.GetChildrenAsync(UserId, ct);

    /// <summary>Whether the caller acts as Supervisor for the student, in a branch they may work in.</summary>
    public async Task<bool> SupervisesAsync(Guid studentId, CancellationToken ct) =>
        await FindStudentAsync(studentId, ct) is { } student && await SupervisesAsync(student, ct);

    private async Task<bool> SupervisesAsync(StudentSummary student, CancellationToken ct) =>
        await supervision.CanActAsSupervisorAsync(UserId, student.Id, ct) && await scope.CanAccessBranchAsync(student.BranchId, null, ct);

    /// <summary>Whether there is any branch the caller is a Supervisor of. For the others a list of the students they supervise
    /// is empty before anything is read.</summary>
    public async Task<bool> SupervisesAnyoneAsync(CancellationToken ct) =>
        await users.GetSpecialEducationScopeAsync(UserId, ct) is { IsHeadSupervisor: true } or { SupervisorBranchIds.Count: > 0 };

    /// <summary>Those of <paramref name="studentIds"/> the caller supervises, optionally in one branch only.</summary>
    public async Task<IReadOnlyList<StudentSummary>> SupervisedAsync(IReadOnlyCollection<Guid> studentIds, Guid? branchId, CancellationToken ct)
    {
        IReadOnlyList<Guid> actsOn = await supervision.WhereCanActAsSupervisorAsync(UserId, studentIds, ct);
        return actsOn.Count == 0 ? [] : await InReachAsync((await students.GetAsync(actsOn, ct)).Where(s => branchId is null || s.BranchId == branchId), ct);
    }
}
