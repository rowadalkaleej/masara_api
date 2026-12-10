using Education.Contracts.Teaching;
using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using Students.Contracts;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

internal sealed class StudentDirectory(StudentsDbContext db, IEducationDirectory education, IBranchDirectory branches, ITeacherDirectory teachers, Enrolments.EnrolmentReads enrolments)
    : IStudentDirectory
{
    public async Task<IReadOnlyList<StudentSummary>> GetAsync(IEnumerable<Guid> studentIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. studentIds.Distinct()];
        return await db.Students.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new StudentSummary(s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn, s.BranchId)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> GetGuardianUsersAsync(Guid studentId, CancellationToken ct = default) =>
        await db.Guardians.AsNoTracking().Where(g => g.StudentId == studentId && g.HasAccess).Select(g => g.UserId).Distinct().ToListAsync(ct);

    public async Task<EnrolmentSummary?> GetEnrolmentAsync(Guid enrolmentId, CancellationToken ct = default)
    {
        if (await db.Enrolments.AsNoTracking().SingleOrDefaultAsync(e => e.Id == enrolmentId, ct) is not { } e)
        {
            return null;
        }

        StructureSummary? grade = (await education.GetGradesAsync([e.GradeId], ct)).SingleOrDefault();
        GroupSummary? group = (await education.GetGroupsAsync([e.GroupId], ct)).SingleOrDefault();
        BranchSummary? branch = (await branches.GetManyAsync([e.BranchId], ct)).SingleOrDefault();
        return new EnrolmentSummary(e.Id, e.StudentId, grade?.NameAr, grade?.NameEn, group?.NameAr, group?.NameEn, branch?.NameAr, branch?.NameEn);
    }

    public async Task<IReadOnlySet<Guid>> GetTaughtStudentIdsAsync(Guid userId, Guid branchId, CancellationToken ct = default)
    {
        if (await enrolments.CurrentTermAsync(ct) is not { } term)
        {
            return new HashSet<Guid>();
        }

        List<TeachingAssignmentRef> assignments = [.. (await teachers.GetAssignmentsAsync(userId, term.Id, ct)).Where(a => a.BranchId == branchId)];
        Guid[] groups = [.. assignments.Where(a => a.GroupId is not null).Select(a => a.GroupId!.Value).Distinct()];
        Guid[] grades = [.. assignments.Where(a => a.GroupId is null && a.GradeId is not null).Select(a => a.GradeId!.Value).Distinct()];
        if (groups.Length == 0 && grades.Length == 0)
        {
            return new HashSet<Guid>();
        }

        return (await db.Enrolments.AsNoTracking()
            .Where(e => e.BranchId == branchId && e.AcademicYearId == term.AcademicYearId && e.Status == Domain.Enrolments.EnrolmentStatus.Enrolled
                && (groups.Contains(e.GroupId) || grades.Contains(e.GradeId)))
            .Select(e => e.StudentId).ToListAsync(ct)).ToHashSet();
    }

    public Task<bool> IsGuardianWithAccessAsync(Guid userId, Guid studentId, CancellationToken ct = default) =>
        db.Guardians.AsNoTracking().AnyAsync(g => g.StudentId == studentId && g.UserId == userId && g.HasAccess, ct);

    public async Task<CurrentEnrolment?> GetCurrentEnrolmentAsync(Guid studentId, CancellationToken ct = default) =>
        await db.Enrolments.AsNoTracking().Where(e => e.StudentId == studentId && e.Status == Domain.Enrolments.EnrolmentStatus.Enrolled)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => new CurrentEnrolment(e.StudentId, e.BranchId, e.AcademicYearId, e.GradeId, e.GroupId))
            .FirstOrDefaultAsync(ct);
}
