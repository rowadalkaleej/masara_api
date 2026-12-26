using BuildingBlocks;
using BuildingBlocks.Scope;
using Diagnosis.Contracts.CareTeam;
using Identity.Contracts.Users;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Who is on the care team of a student with access now. As in the Diagnosis module, being on it counts while they work
/// as a teacher or specialist in the branch the student is in.</summary>
internal sealed class CareTeamReads(
    ICareTeamDirectory careTeams, IUserDirectory users, IStudentDirectory students, IScopeContext scope, ICurrentUser currentUser)
{
    public async Task<IReadOnlySet<Guid>> OfAsync(StudentSummary student, CancellationToken ct)
    {
        Guid[] members = [.. (await careTeams.GetMembersAsync([student.Id], ct)).Select(m => m.UserId)];
        return members.Length == 0
            ? new HashSet<Guid>()
            : (await users.GetTeachersAndSpecialistsAsync([student.BranchId], members, ct)).Select(w => w.UserId).ToHashSet();
    }

    /// <summary>Those of the students whose care team the signed-in user is on. A deactivated branch is out of reach.</summary>
    public async Task<IReadOnlySet<Guid>> StudentsOfCallerAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        Guid me = currentUser.UserId ?? Guid.Empty;
        Guid[] on = studentIds.Count == 0 ? [] : [.. (await careTeams.GetMembersAsync(studentIds, ct)).Where(m => m.UserId == me).Select(m => m.StudentId)];
        if (on.Length == 0)
        {
            return new HashSet<Guid>();
        }

        IReadOnlyList<StudentSummary> about = await students.GetAsync(on, ct);
        HashSet<Guid> branches = [];
        foreach (TeacherOrSpecialist works in await users.GetTeachersAndSpecialistsAsync(about.Select(s => s.BranchId).Distinct(), [me], ct))
        {
            if (await scope.CanAccessBranchAsync(works.BranchId, null, ct))
            {
                branches.Add(works.BranchId);
            }
        }

        return about.Where(s => branches.Contains(s.BranchId)).Select(s => s.Id).ToHashSet();
    }
}
