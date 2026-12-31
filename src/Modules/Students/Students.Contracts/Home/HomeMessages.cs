using BuildingBlocks.Messaging;
using Students.Contracts.Scores;

namespace Students.Contracts.Home;

// Role dashboards plan (plans/role-dashboards/implementation.md, A2): the Students part of the signed-in user's home.
// Every part is filtered to what the caller may see; a part the caller has no permission for comes back empty.

/// <summary>Students of one branch the caller may see (<c>students.view</c>). Approval counts are filled only where the
/// caller holds <c>students.results.approve</c>, else null. A year result to approve is saved and not approved, of any year, and counts in the branch
/// where that year ended.</summary>
public sealed record HomeBranchStudents(Guid BranchId, int Active, int Applicants, int? SheetsToApprove, int? YearResultsToApprove);

/// <summary>Students enrolled this year in a grade of a branch (for the stage bar).</summary>
public sealed record HomeGradeStudents(Guid BranchId, Guid GradeId, string GradeNameAr, string GradeNameEn, int Students);

/// <summary>One subject the caller teaches this term and how far its marks are entered.</summary>
public sealed record HomeTeachingSheet(
    Guid BranchId, Guid? GroupId, string? GroupNameAr, string? GroupNameEn, Guid GradeId, Guid GradeSubjectId, string SubjectNameAr,
    string SubjectNameEn, Guid TermId, DateOnly TermEndDate, int Students, int Entered);

/// <summary><c>YearResultsWaiting</c> is where the year results to approve are, by year and group: the sum of a branch is its <c>YearResultsToApprove</c>.</summary>
public sealed record StudentsHome(
    IReadOnlyList<HomeBranchStudents> Branches,
    IReadOnlyList<WaitingYearResults> YearResultsWaiting,
    IReadOnlyList<HomeGradeStudents> Grades,
    int? MyStudents,
    IReadOnlyList<HomeTeachingSheet> Teaching);

public sealed record GetStudentsHomeQuery : IQuery<StudentsHome>;
