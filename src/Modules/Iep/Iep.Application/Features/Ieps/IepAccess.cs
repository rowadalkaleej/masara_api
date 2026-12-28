using BuildingBlocks;
using BuildingBlocks.Persistence;
using BuildingBlocks.Scope;
using Diagnosis.Contracts.CareTeam;
using Identity.Contracts.Users;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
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
/// <param name="ReadsMedications">They read the names and doses of the medications.</param>
/// <param name="IsOnCareTeam">They are a care team member with access, also when they are a Supervisor as well.</param>
internal sealed record StudentIepRights(
    IepRight Right, StudentSummary? Student, Guid? MemberId = null, bool ReadsMedications = false, bool IsOnCareTeam = false)
{
    public static readonly StudentIepRights None = new(IepRight.None, null);

    /// <summary>Whoever works on the IEP picks among the objectives that the catalog offers.</summary>
    public bool MayAddObjective => Right == IepRight.Change || MemberId is not null;

    /// <summary>The same people: what they suggest waits for a Supervisor.</summary>
    public bool MaySuggest => MayAddObjective;

    /// <summary>The same people. Only a Supervisor removes one.</summary>
    public bool MayAddConsultation => MayAddObjective;

    /// <summary>The same people. The Branch Managers and the others who only read the IEP are not given them.</summary>
    public bool MayReadDoneMarks => MayAddObjective;

    /// <summary>The same people. For the others who read the IEP there is no report before a Supervisor published it.</summary>
    public bool MayReadDraftReports => MayAddObjective;

    /// <summary>One that was published stays readable for all of them, whatever came after.</summary>
    public bool MayReadReport(ReportStatus status) =>
        status is ReportStatus.Draft or ReportStatus.Discarded ? MayReadDraftReports : Right != IepRight.None;

    /// <summary>A Supervisor on any objective, and who is responsible for it.</summary>
    public bool MayNoteOn(IepObjective objective) => Right == IepRight.Change || MemberId is { } member && objective.ResponsibleId == member;

    /// <summary>Not a Supervisor who is not on the care team: the review itself is theirs to write.</summary>
    public bool MayWriteReviewView => IsOnCareTeam;

    /// <summary>Who added it corrects it while they are on the care team.</summary>
    public bool MayCorrect(IepConsultation entry) => Right == IepRight.Change || MemberId is { } member && entry.AddedBy == member;

    /// <summary>Who wrote a Pending objective changes it too, whoever is responsible for it.</summary>
    public bool MayEdit(IepObjective objective) =>
        Right == IepRight.Change || MemberId is { } member && (objective.ResponsibleId == member || objective.IsPending && objective.AuthorId == member);

    /// <summary>A Supervisor any session, and who holds it while they are on the care team. Nobody else reads what a Draft says, also not the provider
    /// while a substitute holds it.</summary>
    public bool MayRecord(Session session) => Right == IepRight.Change || MemberId is { } member && session.HolderId == member;

    /// <summary>Why who may record a session records no result of this objective; null when they do. A provider has those that they are responsible for,
    /// a substitute those of the provider, and a Supervisor all of the IEP. This is the one place for it, but for
    /// a held date that moves before the day of a follow-up check which stays as it is: <see cref="SessionEditWrites"/> refuses that.</summary>
    /// <param name="session">With its results. A Complete one keeps what was recorded before the objective was Mastered or Stopped, or had nobody
    /// responsible any more. That can be wrong, and is still put right.</param>
    /// <param name="checkOfMastery">Of the result that the session has or gets. The check of an earlier mastery was in order when it was entered, and nothing about
    /// the objective now is in its way, unless that was Stopped. There is still only one.</param>
    /// <param name="heldDate">Of the session as it is, or as the caller makes it. Null for none yet.</param>
    public ResultRefusal? RefusalOfResult(Session session, IepObjective objective, int? checkOfMastery, ChecksOnRecord checks, DateOnly? heldDate) =>
        Right != IepRight.Change && (MemberId is not { } member || objective.ResponsibleId != (session.SubstituteId == member ? session.ProviderId : member))
            ? ResultRefusal.NotYours
        : objective.IsPending ? ResultRefusal.Pending
        : session.Status == SessionStatus.Complete && session.ResultOf(objective.Id) is not null ? null
        : checkOfMastery is { } mastery && mastery != objective.CurrentMastery && objective.Status != IepObjectiveStatus.Stopped
            ? checks.IsInAnother(session, objective, mastery) ? ResultRefusal.Mastered : null
        : objective.Status switch
        {
            IepObjectiveStatus.Mastered => !checks.HasRoomIn(session, objective) ? ResultRefusal.Mastered
                : heldDate < objective.CheckOn ? ResultRefusal.BeforeCheck : null,
            IepObjectiveStatus.Stopped => ResultRefusal.Stopped,
            _ => objective.ResponsibleId is null ? ResultRefusal.NoResponsible : null,
        };
}

/// <summary>Where the follow-up checks of the objectives of an IEP are recorded.</summary>
/// <param name="Today">In the branch of the student.</param>
/// <param name="SessionOf">By objective and mastery, the session that has the check, whatever the status of that session.</param>
internal sealed record ChecksOnRecord(DateOnly Today, IReadOnlyDictionary<(Guid ObjectiveId, int Mastery), Guid> SessionOf)
{
    /// <summary>Whether the session can take the check: its day has come, and no other session has it. A normal result from before the mastery keeps its
    /// place.</summary>
    /// <param name="session">With its results.</param>
    /// <param name="objective">A Mastered one.</param>
    public bool HasRoomIn(Session session, IepObjective objective) => objective.CheckOn <= Today
        && (SessionOf.TryGetValue((objective.Id, objective.MasteryNumber), out Guid recordedIn)
            ? recordedIn == session.Id : session.ResultOf(objective.Id) is null);

    /// <summary>Whether another session has the check of this mastery.</summary>
    public bool IsInAnother(Session session, IepObjective objective, int mastery) =>
        SessionOf.TryGetValue((objective.Id, mastery), out Guid recordedIn) && recordedIn != session.Id;
}

internal sealed class FollowUpCheckReads(IepDbContext db, BranchDateReads dates)
{
    /// <summary>Also of the Drafts that the caller does not read, so a refusal that comes of it says nothing of a session.</summary>
    public async Task<ChecksOnRecord> OfAsync(Guid iepId, StudentSummary student, CancellationToken ct) => new(
        await dates.TodayAsync(student, ct),
        await db.SessionResults.Where(r => r.CheckOfMastery != null && db.Objectives.Any(o => o.Id == r.ObjectiveId && o.IepId == iepId))
            .Select(r => new { r.ObjectiveId, Mastery = r.CheckOfMastery!.Value, r.SessionId })
            .ToDictionaryAsync(r => (r.ObjectiveId, r.Mastery), r => r.SessionId, ct));
}

/// <summary>
/// The one place for who may do what with an IEP, by the branch the student is in now. The Supervisors of that branch and the
/// Head Supervisor change it. The care team members read it while they work as a teacher or specialist there, add objectives to it,
/// change those they are responsible for and the Pending ones they wrote, suggest support services and accommodations, log
/// consultations, correct those they logged, add their own view to a review, and record the sessions they hold. The Branch Managers and Academic Coordinators of the
/// branch only read it, and so do the Organization Administrators in every branch. It goes by the staff roles held, as in Diagnosis, never by a permission: everyone else gets
/// nothing, the Platform Administrator and the guardians included. The medications have fewer readers: the
/// Supervisors, the care team members who are specialists in the branch, and its Branch Managers. Who teaches the student's group and
/// is none of these gets nothing of the IEP but the view of <see cref="TeachesAsync"/>, and a guardian nothing but that of
/// <see cref="OwnChildAsync"/>.
/// </summary>
internal sealed class IepAccess(
    IepDbContext db, IStudentDirectory students, ISpecialEducationSupervision supervision, ICareTeamDirectory careTeams, IUserDirectory users,
    GroupTeacherReads groupTeachers, IScopeContext scope, ICurrentUser currentUser)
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

        // Someone can be a teacher on the care team and hold one of the other roles as well.
        TeacherOrSpecialist? member = inReach ? await OnCareTeamAsync(student, ct) : null;
        if (inReach && await supervision.CanActAsSupervisorAsync(UserId, student.Id, ct))
        {
            return new StudentIepRights(IepRight.Change, student, ReadsMedications: true, IsOnCareTeam: member is not null);
        }

        bool readsBranch = await ReadsBranchAsync(student.BranchId, ct);
        return member is null && !readsBranch && !(await users.GetOrganizationAdministratorsAsync(ct)).Contains(UserId)
            ? StudentIepRights.None
            : new StudentIepRights(
                IepRight.Read, student, MemberId: member?.UserId,
                ReadsMedications: member is { IsSpecialist: true } || readsBranch && await users.HoldsBranchManagerRoleAsync(UserId, student.BranchId, ct),
                IsOnCareTeam: member is not null);
    }

    /// <summary>The same for the student of an IEP; none when there is no such IEP.</summary>
    public async Task<StudentIepRights> ToIepAsync(Guid iepId, CancellationToken ct) =>
        await StudentOfAsync(iepId, ct) is { } studentId ? await ToStudentAsync(studentId, ct) : StudentIepRights.None;

    /// <summary>The same for a command, which holds the lock of the student's IEPs from here on. While it waited for the lock, the student can have
    /// moved or left, and the caller can have lost their role or their place on the care team.</summary>
    public async Task<StudentIepRights> LockStudentAsync(Guid studentId, CancellationToken ct)
    {
        await db.Database.LockAsync(IepLocks.Student, studentId, ct);
        return await ToStudentAsync(studentId, ct);
    }

    /// <summary>The same for the student of an IEP, which somebody can have deleted meanwhile; none when there was no such IEP.</summary>
    public async Task<StudentIepRights> LockIepAsync(Guid iepId, CancellationToken ct) =>
        await StudentOfAsync(iepId, ct) is { } studentId ? await LockStudentAsync(studentId, ct) : StudentIepRights.None;

    /// <summary>Why the caller may not; null when they may. A reader is told so, and for everyone else there is no such IEP.</summary>
    /// <param name="refusal">What a reader is told; null for the refusal of what only a Supervisor does.</param>
    public static Error? RefusalOf(StudentIepRights rights, bool may, Error? refusal = null) =>
        may ? null : rights.Right == IepRight.None ? IepErrors.IepNotFound : refusal ?? IepErrors.IepSupervisorOnly;

    /// <summary>Those of the students whose objectives the caller works on (<see cref="StudentIepRights.MayAddObjective"/>), for a
    /// list.</summary>
    public async Task<IReadOnlyList<StudentSummary>> WorksOnAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        List<StudentSummary> inReach = await InReachAsync(studentIds, ct);
        if (inReach.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. inReach.Select(s => s.Id)];
        IReadOnlyList<Guid> supervised = await supervision.WhereCanActAsSupervisorAsync(UserId, ids, ct);
        IReadOnlyList<StudentSummary> onTeam = await OnCareTeamAsync(inReach, ct);
        return inReach.FindAll(s => supervised.Contains(s.Id) || onTeam.Contains(s));
    }

    /// <summary>Those of the students whose IEPs the caller changes, for a list.</summary>
    public async Task<IReadOnlyList<StudentSummary>> SupervisesAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        List<StudentSummary> inReach = await InReachAsync(studentIds, ct);
        IReadOnlyList<Guid> supervised = inReach.Count == 0 ? [] : await supervision.WhereCanActAsSupervisorAsync(UserId, [.. inReach.Select(s => s.Id)], ct);
        return inReach.FindAll(s => supervised.Contains(s.Id));
    }

    /// <summary>What the caller may do for those of the students on whose care team they are with access now, for a list. Being their Supervisor alone does
    /// not count. Nothing is said of the medications.</summary>
    public async Task<IReadOnlyList<StudentIepRights>> OnCareTeamsAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        if (await InReachAsync(studentIds, ct) is not { Count: > 0 } inReach || await OnCareTeamAsync(inReach, ct) is not { Count: > 0 } onTeam)
        {
            return [];
        }

        IReadOnlyList<Guid> supervised = await supervision.WhereCanActAsSupervisorAsync(UserId, [.. onTeam.Select(s => s.Id)], ct);
        return
        [
            .. onTeam.Select(s => supervised.Contains(s.Id)
                ? new StudentIepRights(IepRight.Change, s, IsOnCareTeam: true)
                : new StudentIepRights(IepRight.Read, s, MemberId: UserId, IsOnCareTeam: true)),
        ];
    }

    /// <summary>Those of the students whose group the caller teaches now. It gives the accommodations of their Active IEPs and nothing else,
    /// whatever other access the caller has or has not.</summary>
    public async Task<IReadOnlyList<StudentSummary>> TeachesAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        List<StudentSummary> inReach = await InReachAsync(studentIds, ct);
        ILookup<Guid, Guid> teachers = await groupTeachers.OfAsync(inReach, ct);
        return inReach.FindAll(s => teachers[s.Id].Contains(UserId));
    }

    /// <summary>The student when they are the caller's own child, by the rule of the parent area; null for anyone else. It gives what a Supervisor
    /// lets the guardians read (<see cref="GuardianIepReads"/>) and nothing else.</summary>
    public async Task<StudentSummary?> OwnChildAsync(Guid studentId, CancellationToken ct) =>
        (await students.GetChildrenAsync(UserId, ct)).Contains(studentId) ? (await students.GetAsync([studentId], ct)).SingleOrDefault() : null;

    private Task<Guid?> StudentOfAsync(Guid iepId, CancellationToken ct) =>
        db.Ieps.Where(i => i.Id == iepId).Select(i => (Guid?)i.StudentId).SingleOrDefaultAsync(ct);

    /// <summary>A deactivated branch is out of reach of its own staff.</summary>
    private async Task<List<StudentSummary>> InReachAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        List<StudentSummary> inReach = [];
        foreach (IGrouping<Guid, StudentSummary> branch in (await students.GetAsync(studentIds, ct)).GroupBy(s => s.BranchId))
        {
            if (await scope.CanAccessBranchAsync(branch.Key, null, ct))
            {
                inReach.AddRange(branch);
            }
        }

        return inReach;
    }

    private async Task<IReadOnlyList<StudentSummary>> OnCareTeamAsync(List<StudentSummary> inReach, CancellationToken ct)
    {
        var onTeam = (await careTeams.GetMembersAsync([.. inReach.Select(s => s.Id)], ct)).Where(m => m.UserId == UserId).Select(m => m.StudentId).ToHashSet();
        var worksIn = (await users.GetTeachersAndSpecialistsAsync(inReach.Select(s => s.BranchId).Distinct(), [UserId], ct)).Select(w => w.BranchId).ToHashSet();
        return inReach.FindAll(s => onTeam.Contains(s.Id) && worksIn.Contains(s.BranchId));
    }

    /// <summary>As what the caller works in the branch while they are on the care team; null when they are not.</summary>
    private async Task<TeacherOrSpecialist?> OnCareTeamAsync(StudentSummary student, CancellationToken ct) =>
        (await careTeams.GetMembersAsync([student.Id], ct)).Any(m => m.UserId == UserId)
            ? (await users.GetTeachersAndSpecialistsAsync([student.BranchId], [UserId], ct)).SingleOrDefault()
            : null;

    private async Task<bool> ReadsBranchAsync(Guid branchId, CancellationToken ct) =>
        await scope.CanAccessBranchAsync(branchId, StudentsPermissions.StudentsView, ct)
            && (await users.GetManagersAndCoordinatorsOfBranchAsync(branchId, ct)).Contains(UserId);
}
