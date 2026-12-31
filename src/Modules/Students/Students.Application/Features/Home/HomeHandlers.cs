using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Education.Contracts;
using Education.Contracts.Operations;
using Education.Contracts.Teaching;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Enrolments;
using Students.Application.Features.Students;
using Students.Contracts;
using Students.Contracts.Home;
using Students.Domain.Enrolments;
using Students.Domain.Scores;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Home;

/// <summary>
/// The Students part of the home page (role dashboards A2). Counts per branch where the caller holds
/// <c>students.view</c>; approval counts where they also hold <c>students.results.approve</c>; "my students" from
/// <c>students.view_assigned</c>; marks progress of what the caller teaches this term. Queries run one after another
/// (the module contexts share one connection).
/// </summary>
internal sealed class GetStudentsHomeHandler(
    StudentsDbContext db, IScopeContext scope, ICurrentUser currentUser, StudentAccess access, EnrolmentReads enrolments,
    ITeacherDirectory teachers, IEducationDirectory education)
    : IQueryHandler<GetStudentsHomeQuery, StudentsHome>
{
    public async Task<Result<StudentsHome>> HandleAsync(GetStudentsHomeQuery query, CancellationToken ct = default)
    {
        Guid? yearId = await education.GetCurrentYearAsync(ct);
        IReadOnlySet<Guid> viewable = await scope.GetAccessibleBranchIdsAsync(StudentsPermissions.StudentsView, ct);
        IReadOnlySet<Guid> approving = await scope.GetAccessibleBranchIdsAsync(StudentsPermissions.ResultsApprove, ct);
        Guid[] branchIds = [.. viewable];

        var students = await db.Students.AsNoTracking().Where(s => branchIds.Contains(s.BranchId))
            .GroupBy(s => new { s.BranchId, s.Status }).Select(g => new { g.Key.BranchId, g.Key.Status, Count = g.Count() }).ToListAsync(ct);

        Guid[] approveIn = [.. approving.Where(viewable.Contains)];
        Dictionary<Guid, int> sheets = await SheetsToApproveAsync(approveIn, ct);
        Dictionary<Guid, int> years = await YearResultsToApproveAsync(approveIn, ct);

        List<HomeBranchStudents> branches = [.. branchIds.Order().Select(b => new HomeBranchStudents(
            b,
            students.Where(s => s.BranchId == b && s.Status.IsAtTheSchool()).Sum(s => s.Count),
            students.Where(s => s.BranchId == b && s.Status == StudentStatus.Applicant).Sum(s => s.Count),
            approving.Contains(b) ? sheets.GetValueOrDefault(b) : null,
            approving.Contains(b) ? years.GetValueOrDefault(b) : null))];

        var byGrade = yearId is not { } y || branchIds.Length == 0 ? [] : await db.Enrolments.AsNoTracking()
            .Where(e => e.AcademicYearId == y && e.Status == EnrolmentStatus.Enrolled && branchIds.Contains(e.BranchId))
            .GroupBy(e => new { e.BranchId, e.GradeId }).Select(g => new { g.Key.BranchId, g.Key.GradeId, Count = g.Count() })
            .ToListAsync(ct);
        Dictionary<Guid, StructureSummary> gradeNames = byGrade.Count == 0 ? [] : (await education.GetGradesAsync(byGrade.Select(g => g.GradeId).Distinct(), ct))
            .ToDictionary(g => g.Id);
        List<HomeGradeStudents> grades = [.. byGrade.OrderBy(g => g.BranchId).ThenBy(g => gradeNames.GetValueOrDefault(g.GradeId)?.Code)
            .Select(g => new HomeGradeStudents(g.BranchId, g.GradeId, gradeNames.GetValueOrDefault(g.GradeId)?.NameAr ?? "—",
                gradeNames.GetValueOrDefault(g.GradeId)?.NameEn ?? "—", g.Count))];

        return new StudentsHome(branches, grades, await MyStudentsAsync(ct), await TeachingAsync(ct));
    }

    /// <summary>Year results of any year that are saved and not approved, by the branch where that year ended: they are in the list of the group there. The
    /// enrolment that a result was saved from can be older than a transfer, so all of the student's year are read, of these results alone.</summary>
    private async Task<Dictionary<Guid, int>> YearResultsToApproveAsync(Guid[] branchIds, CancellationToken ct)
    {
        if (branchIds.Length == 0)
        {
            return [];
        }

        List<Enrolment> ofDrafts = await (
                from r in db.YearResults.AsNoTracking()
                where r.Status == ScoreStatus.Draft
                    && db.Enrolments.Any(e => e.StudentId == r.StudentId && e.AcademicYearId == r.AcademicYearId && branchIds.Contains(e.BranchId))
                join e in db.Enrolments.AsNoTracking() on new { r.StudentId, r.AcademicYearId } equals new { e.StudentId, e.AcademicYearId }
                select e)
            .ToListAsync(ct);
        return ofDrafts.GroupBy(e => (e.StudentId, e.AcademicYearId)).CountBy(g => g.LastOfYear().BranchId).ToDictionary();
    }

    /// <summary>Score sheets (group × subject × term) with entries submitted and waiting for approval.</summary>
    private async Task<Dictionary<Guid, int>> SheetsToApproveAsync(Guid[] branchIds, CancellationToken ct)
    {
        if (branchIds.Length == 0)
        {
            return [];
        }

        var marks = await (
                from s in db.Scores.AsNoTracking()
                join e in db.Enrolments.AsNoTracking() on s.EnrolmentId equals e.Id
                where s.Status == ScoreStatus.Submitted && branchIds.Contains(e.BranchId)
                select new { e.BranchId, e.GroupId, s.GradeSubjectId, s.TermId })
            .Distinct().ToListAsync(ct);
        var levels = await (
                from s in db.TermLevels.AsNoTracking()
                join e in db.Enrolments.AsNoTracking() on s.EnrolmentId equals e.Id
                where s.Status == ScoreStatus.Submitted && branchIds.Contains(e.BranchId)
                select new { e.BranchId, e.GroupId, s.GradeSubjectId, s.TermId })
            .Distinct().ToListAsync(ct);
        return marks.Concat(levels).Distinct().GroupBy(x => x.BranchId).ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>The students the caller teaches this term, where they hold only the assigned view.</summary>
    private async Task<int?> MyStudentsAsync(CancellationToken ct)
    {
        IReadOnlySet<Guid> assigned = await scope.GetAccessibleBranchIdsAsync(StudentsPermissions.StudentsViewAssigned, ct);
        if (assigned.Count == 0)
        {
            return null;
        }

        int count = 0;
        foreach (Guid branchId in assigned.Order())
        {
            count += (await access.AssignedStudentIdsAsync(branchId, ct)).Count;
        }

        return count;
    }

    /// <summary>What the caller teaches this term in branches where they may enter marks, with marks entered so far.</summary>
    private async Task<IReadOnlyList<HomeTeachingSheet>> TeachingAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } me || await enrolments.CurrentTermAsync(ct) is not { } term)
        {
            return [];
        }

        IReadOnlySet<Guid> enterAssigned = await scope.GetAccessibleBranchIdsAsync(StudentsPermissions.ScoresEnterAssigned, ct);
        IReadOnlySet<Guid> enterAll = await scope.GetAccessibleBranchIdsAsync(StudentsPermissions.ScoresEnter, ct);
        List<TeachingAssignmentRef> assignments = [.. (await teachers.GetAssignmentsAsync(me, term.Id, ct))
            .Where(a => a.GradeSubjectId is not null && a.GradeId is not null && (enterAssigned.Contains(a.BranchId) || enterAll.Contains(a.BranchId)))
            .DistinctBy(a => (a.BranchId, a.GroupId, a.GradeSubjectId))];
        if (assignments.Count == 0)
        {
            return [];
        }

        var groups = (await education.GetGroupsAsync(
            assignments.Where(a => a.GroupId is not null).Select(a => a.GroupId!.Value).Distinct(), ct)).ToDictionary(g => g.Id);
        var subjects = (await education.GetSubjectScalesAsync(
                assignments.Select(a => a.GradeSubjectId!.Value).Distinct(), null, ct))
            .GroupBy(s => s.GradeSubjectId).ToDictionary(g => g.Key, g => g.First());

        // Two queries for every class taught (review finding 5): the enrolled students of all of them, then the
        // marks entered for all of them, counted in memory.
        Guid[] branchIds = [.. assignments.Select(a => a.BranchId).Distinct()];
        Guid[] groupIds = [.. assignments.Where(a => a.GroupId is not null).Select(a => a.GroupId!.Value).Distinct()];
        Guid[] gradeIds = [.. assignments.Where(a => a.GroupId is null).Select(a => a.GradeId!.Value).Distinct()];
        Guid[] gradeSubjectIds = [.. assignments.Select(a => a.GradeSubjectId!.Value).Distinct()];
        var enrolledRows = await db.Enrolments.AsNoTracking()
            .Where(e => branchIds.Contains(e.BranchId) && e.AcademicYearId == term.AcademicYearId && e.Status == EnrolmentStatus.Enrolled
                && (groupIds.Contains(e.GroupId) || gradeIds.Contains(e.GradeId)))
            .Select(e => new { e.Id, e.BranchId, e.GroupId, e.GradeId })
            .ToListAsync(ct);
        Guid[] enrolmentIds = [.. enrolledRows.Select(e => e.Id)];
        HashSet<(Guid EnrolmentId, Guid GradeSubjectId)> marked = enrolmentIds.Length == 0 ? [] : [.. (await db.Scores.AsNoTracking()
                .Where(x => x.TermId == term.Id && gradeSubjectIds.Contains(x.GradeSubjectId) && enrolmentIds.Contains(x.EnrolmentId))
                .Select(x => new { x.EnrolmentId, x.GradeSubjectId })
                .Union(db.TermLevels.AsNoTracking()
                    .Where(x => x.TermId == term.Id && gradeSubjectIds.Contains(x.GradeSubjectId) && enrolmentIds.Contains(x.EnrolmentId))
                    .Select(x => new { x.EnrolmentId, x.GradeSubjectId }))
                .ToListAsync(ct))
            .Select(x => (x.EnrolmentId, x.GradeSubjectId))];

        List<HomeTeachingSheet> sheets = [];
        foreach (TeachingAssignmentRef a in assignments)
        {
            Guid gradeSubjectId = a.GradeSubjectId!.Value;
            Guid[] enrolled = [.. enrolledRows
                .Where(e => e.BranchId == a.BranchId && (a.GroupId != null ? e.GroupId == a.GroupId : e.GradeId == a.GradeId))
                .Select(e => e.Id)];
            int entered = enrolled.Count(id => marked.Contains((id, gradeSubjectId)));
            GroupSummary? group = a.GroupId is { } g ? groups.GetValueOrDefault(g) : null;
            GradeSubjectScale? subject = subjects.GetValueOrDefault(gradeSubjectId);
            sheets.Add(new HomeTeachingSheet(a.BranchId, a.GroupId, group?.NameAr, group?.NameEn, a.GradeId!.Value, gradeSubjectId,
                subject?.SubjectNameAr ?? "—", subject?.SubjectNameEn ?? "—", term.Id, term.EndDate, enrolled.Length, entered));
        }

        return [.. sheets.OrderBy(s => s.Students - s.Entered == 0).ThenBy(s => s.SubjectNameEn)];
    }
}
