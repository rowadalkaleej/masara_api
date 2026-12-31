using BuildingBlocks;
using BuildingBlocks.Scope;
using Education.Contracts.Teaching;
using Microsoft.EntityFrameworkCore;
using Students.Application.Features.Enrolments;
using Students.Contracts;
using Students.Domain.Enrolments;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

/// <summary>
/// Who may see or change a student: the permission held in the student's branch. Outside it the student does not
/// exist for the caller (404), as for branch-scoped messages.
/// </summary>
internal sealed class StudentAccess(StudentsDbContext db, IScopeContext scope, ICurrentUser currentUser, ITeacherDirectory teachers, EnrolmentReads enrolments)
{
    /// <summary>The student, tracked, when the caller holds <paramref name="permission"/> in its branch.</summary>
    public async Task<Student?> FindAsync(Guid id, string permission, CancellationToken ct)
    {
        Student? student = await db.Students.SingleOrDefaultAsync(s => s.Id == id, ct);
        return student is not null && await scope.CanAccessBranchAsync(student.BranchId, permission, ct) ? student : null;
    }

    /// <summary>The student, tracked, when the caller may view it: <c>students.view</c> in its branch, or
    /// <c>students.view_assigned</c> and the student is in a group the caller teaches this term (S16).</summary>
    public async Task<Student?> FindViewableAsync(Guid id, CancellationToken ct)
    {
        Student? student = await db.Students.SingleOrDefaultAsync(s => s.Id == id, ct);
        return student is not null && await CanViewAsync(student, ct) ? student : null;
    }

    public async Task<bool> CanViewAsync(Student student, CancellationToken ct) => (await ViewableAsync([student], ct)).Contains(student.Id);

    /// <summary>Which of the students the caller may view, by the rule of <see cref="FindViewableAsync"/>. The students they teach are read at most once for
    /// each branch.</summary>
    public async Task<IReadOnlySet<Guid>> ViewableAsync(IEnumerable<Student> students, CancellationToken ct)
    {
        HashSet<Guid> viewable = [];
        foreach (IGrouping<Guid, Guid> ofBranch in students.GroupBy(s => s.BranchId, s => s.Id))
        {
            if (await scope.CanAccessBranchAsync(ofBranch.Key, StudentsPermissions.StudentsView, ct))
            {
                viewable.UnionWith(ofBranch);
            }
            else if (await scope.CanAccessBranchAsync(ofBranch.Key, StudentsPermissions.StudentsViewAssigned, ct))
            {
                viewable.UnionWith((await AssignedStudentIdsAsync(ofBranch.Key, ct)).Intersect(ofBranch));
            }
        }

        return viewable;
    }

    /// <summary>
    /// The students the caller teaches in the branch this term: those enrolled in a group of one of their teaching
    /// assignments, or in any group of the grade for an assignment with no group (teachers plan rule).
    /// </summary>
    public async Task<IReadOnlySet<Guid>> AssignedStudentIdsAsync(Guid branchId, CancellationToken ct)
    {
        if (currentUser.UserId is not { } user || await enrolments.CurrentTermAsync(ct) is not { } term)
        {
            return new HashSet<Guid>();
        }

        List<TeachingAssignmentRef> assignments = [.. (await teachers.GetAssignmentsAsync(user, term.Id, ct)).Where(a => a.BranchId == branchId)];
        Guid[] groups = [.. assignments.Where(a => a.GroupId is not null).Select(a => a.GroupId!.Value).Distinct()];
        Guid[] grades = [.. assignments.Where(a => a.GroupId is null && a.GradeId is not null).Select(a => a.GradeId!.Value).Distinct()];
        if (groups.Length == 0 && grades.Length == 0)
        {
            return new HashSet<Guid>();
        }

        return (await db.Enrolments.AsNoTracking()
            .Where(e => e.BranchId == branchId && e.AcademicYearId == term.AcademicYearId && e.Status == EnrolmentStatus.Enrolled
                && (groups.Contains(e.GroupId) || grades.Contains(e.GradeId)))
            .Select(e => e.StudentId).ToListAsync(ct)).ToHashSet();
    }

    public Task<bool> CanAsync(Guid branchId, string permission, CancellationToken ct) =>
        scope.CanAccessBranchAsync(branchId, permission, ct);
}
