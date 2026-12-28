using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using Students.Application.Features.MyChildren;
using Students.Contracts;
using Students.Domain.Enrolments;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

internal sealed class StudentDirectory(StudentsDbContext db, IEducationDirectory education, IBranchDirectory branches) : IStudentDirectory
{
    public async Task<IReadOnlyList<StudentSummary>> GetAsync(IEnumerable<Guid> studentIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. studentIds.Distinct()];
        return await SummariesOf(db.Students.Where(s => ids.Contains(s.Id))).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> GetGuardianUsersAsync(Guid studentId, CancellationToken ct = default) =>
        await ParentAccess.LinksAlsoAfterLeaving(db).AsNoTracking().Where(g => g.StudentId == studentId).Select(g => g.UserId).Distinct().ToListAsync(ct);

    public async Task<IReadOnlySet<Guid>> GetStudentsWithAccessAsync(Guid guardianUserId, CancellationToken ct = default) =>
        (await ParentAccess.LinksAlsoAfterLeaving(db).AsNoTracking().Where(g => g.UserId == guardianUserId).Select(g => g.StudentId).ToListAsync(ct)).ToHashSet();

    public async Task<IReadOnlySet<Guid>> GetSuspendedChildrenAsync(Guid guardianUserId, CancellationToken ct = default) =>
        (await ParentAccess.SuspendedLinks(db).AsNoTracking().Where(g => g.UserId == guardianUserId).Select(g => g.StudentId).ToListAsync(ct)).ToHashSet();

    public async Task<IReadOnlySet<Guid>> GetChildrenAsync(Guid guardianUserId, CancellationToken ct = default) =>
        (await ParentAccess.Links(db).AsNoTracking().Where(g => g.UserId == guardianUserId).Select(g => g.StudentId).ToListAsync(ct)).ToHashSet();

    public async Task<IReadOnlyList<Guid>> GetGuardiansSeeingAsync(Guid studentId, CancellationToken ct = default) =>
        await ParentAccess.Links(db).AsNoTracking().Where(g => g.StudentId == studentId).Select(g => g.UserId).Distinct().ToListAsync(ct);

    public async Task<IReadOnlySet<Guid>> GetGuardiansAmongAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        return (await ParentAccess.Links(db).AsNoTracking().Where(g => ids.Contains(g.UserId)).Select(g => g.UserId).Distinct().ToListAsync(ct)).ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> GetIdsInBranchAsync(Guid branchId, CancellationToken ct = default) =>
        (await db.Students.AsNoTracking().Where(s => s.BranchId == branchId).Select(s => s.Id).ToListAsync(ct)).ToHashSet();

    public async Task<IReadOnlyList<StudentSummary>> GetApplicantsAndEnrolledAsync(IEnumerable<Guid> branchIds, CancellationToken ct = default)
    {
        Guid[] branches = [.. branchIds.Distinct()];
        return await SummariesOf(db.Students.Where(
            s => branches.Contains(s.BranchId)
                && (s.Status == StudentStatus.Applicant || s.Status == StudentStatus.Active || s.Status == StudentStatus.Suspended))).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<StudentGroup>> GetGroupsAsync(IEnumerable<Guid> studentIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. studentIds.Distinct()];
        return await db.Enrolments.AsNoTracking()
            .Where(e => ids.Contains(e.StudentId) && e.Status == EnrolmentStatus.Enrolled && db.Students.Any(s => s.Id == e.StudentId && s.BranchId == e.BranchId))
            .Select(e => new StudentGroup(e.StudentId, e.GroupId, e.GradeId)).ToListAsync(ct);
    }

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

    private IQueryable<StudentSummary> SummariesOf(IQueryable<Student> students) => students.AsNoTracking().Select(s => new StudentSummary(
        s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn, s.BranchId, s.Status.ToString(), s.DateOfBirth, s.Gender.ToString(),
        db.Suspensions.Any(x => x.StudentId == s.Id && x.EndedAt == null),
        db.Suspensions.Where(x => x.StudentId == s.Id).Max(x => x.EndedAt)));
}
