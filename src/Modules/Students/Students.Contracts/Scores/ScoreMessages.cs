using BuildingBlocks.Events;
using BuildingBlocks.Messaging;

namespace Students.Contracts.Scores;

// Students plan ST5 (S14, S15, S16): score sheets per group, term and grade subject; results per student and year.
// Permissions are checked in the handlers in the group's branch: scores.view, scores.enter, scores.enter_assigned
// (the caller teaches the grade subject in the group that term) and results.approve.

/// <summary>A grade subject's scale as Education keeps it (S15), with the layout the sheet uses.</summary>
public sealed record SubjectScaleInfo(
    Guid GradeSubjectId,
    Guid SubjectId,
    Guid? ProgramId,
    string SubjectCode,
    string SubjectNameAr,
    string SubjectNameEn,
    decimal MaxMark,
    decimal PassMark,
    decimal? CreditHours,
    decimal? Weight,
    string Layout,
    IReadOnlyList<SheetComponent> Components);

public sealed record SheetComponent(Guid Id, int TermSequence, string NameAr, string NameEn, decimal MaxMark);

/// <summary>A grade subject a sheet can be opened for in the group's grade and programme that term.</summary>
public sealed record ScoreSheetSubject(SubjectScaleInfo Scale, bool CanEnter);

public sealed record ListScoreSheetSubjectsQuery(Guid GroupId, Guid TermId) : IQuery<IReadOnlyList<ScoreSheetSubject>>;

/// <summary>The sheet of one group, term and grade subject; for layout C one term period (1 to 4).</summary>
public sealed record GetScoreSheetQuery(Guid GroupId, Guid TermId, Guid GradeSubjectId, int? Period) : IQuery<ScoreSheet>;

public sealed record ScoreSheet(
    Guid GroupId,
    Guid TermId,
    int TermSequence,
    int? Period,
    SubjectScaleInfo Scale,
    IReadOnlyList<SheetComponent> Components,
    bool CanEnter,
    bool CanApprove,
    bool YearOpen,
    IReadOnlyList<ScoreSheetRow> Rows);

public sealed record ScoreSheetRow(
    Guid EnrolmentId, Guid StudentId, string StudentNumber, string FullNameAr, string? FullNameEn, IReadOnlyList<ScoreCell> Marks, LevelCell? Level);

public sealed record ScoreCell(Guid ComponentId, decimal? Mark, bool IsAbsent, bool IsExempt, string? Status, DateTimeOffset? PublishedAt);

public sealed record LevelCell(Guid? MasteryLevelId, string? Status, DateTimeOffset? PublishedAt);

/// <summary>Saves the entries given; entries not given are left as they are. A mark needs <c>ComponentId</c>
/// (layouts A, B); a level needs the sheet's period (layout C).</summary>
public sealed record SaveScoreSheetCommand(Guid GroupId, Guid TermId, Guid GradeSubjectId, int? Period, IReadOnlyList<ScoreEntry> Entries)
    : ICommand<ScoreSheet>;

public sealed record ScoreEntry(Guid EnrolmentId, Guid? ComponentId, decimal? Mark, bool IsAbsent, bool IsExempt, Guid? MasteryLevelId);

public enum ScoreSheetAction
{
    Submit,
    Approve,
    Publish,
}

/// <summary>Submit (enterers: draft to submitted), approve (<c>results.approve</c>: entered to approved) or publish
/// (<c>results.approve</c>: approved entries become visible to parents) the whole sheet.</summary>
public sealed record ScoreSheetActionCommand(Guid GroupId, Guid TermId, Guid GradeSubjectId, int? Period, ScoreSheetAction Action)
    : ICommand<ScoreSheet>;

// ---------------------------------------------------------------- results

public sealed record ComponentMark(
    Guid ComponentId, int TermSequence, string NameAr, string NameEn, decimal MaxMark, decimal? Mark, bool IsAbsent, bool IsExempt, string? Status, bool Published);

public sealed record PeriodLevel(Guid TermId, int TermSequence, int Period, Guid? MasteryLevelId, string? Code, string? NameAr, string? NameEn, string Status, bool Published);

public sealed record SubjectResult(
    Guid GradeSubjectId,
    string SubjectCode,
    string SubjectNameAr,
    string SubjectNameEn,
    string Layout,
    decimal MaxMark,
    decimal PassMark,
    decimal? CreditHours,
    decimal? Weight,
    IReadOnlyList<ComponentMark> Marks,
    IReadOnlyList<PeriodLevel> Levels,
    decimal? Mark,
    decimal? Percent,
    decimal? WeightedMark,
    decimal? Points,
    bool? Passed);

public sealed record GeneralGradeRef(Guid Id, string Code, string NameAr, string NameEn);

/// <summary>Calculated from the marks now (S-AC-09); <c>Complete</c> is false while marks are missing.</summary>
public sealed record YearCalculation(decimal? TotalWeighted, decimal? Average, decimal? Gpa, GeneralGradeRef? GeneralGrade, bool AllPassed, bool Complete);

public sealed record YearResultItem(
    Guid Id,
    Guid EnrolmentId,
    decimal? ConductMark,
    string? AttendanceNote,
    decimal? TotalWeighted,
    decimal? Average,
    decimal? Gpa,
    GeneralGradeRef? GeneralGrade,
    string? Result,
    int? Session,
    string? GeneralNote,
    DateOnly? IssuedOn,
    string Status,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? PublishedAt,
    uint Version);

public sealed record TermRef(Guid Id, int Sequence, string NameAr, string NameEn);

public sealed record YearResults(
    Guid AcademicYearId,
    Guid EnrolmentId,
    Guid BranchId,
    Guid GradeId,
    string? GradeNameAr,
    string? GradeNameEn,
    IReadOnlyList<TermRef> Terms,
    IReadOnlyList<SubjectResult> Subjects,
    YearCalculation Calculated,
    YearResultItem? Result);

/// <summary>A student's results, newest year first (one year with <paramref name="AcademicYearId"/>).</summary>
public sealed record GetStudentResultsQuery(Guid StudentId, Guid? AcademicYearId) : IQuery<IReadOnlyList<YearResults>>;

/// <summary>One row of a group's results: the student and the year of the group. <c>CanOpenFile</c> is whether the caller may open the student's file, which
/// goes by the branch of the student now. <c>Status</c> is null for who may not.</summary>
public sealed record GroupResultRow(
    Guid StudentId, string StudentNumber, string FullNameAr, string? FullNameEn, string? Status, bool CanOpenFile, YearResults Year);

/// <summary>The year results of every student whose last enrolment of the group's year is in the group, in one call (review fix: the
/// approval screen asked once per student). Who moved on is in the list of the group they moved to. Needs <c>scores.view</c> or <c>results.approve</c> in the group's branch.</summary>
public sealed record GetGroupResultsQuery(Guid GroupId) : IQuery<IReadOnlyList<GroupResultRow>>;

/// <summary>How many year results of a group are saved and not approved. A student counts in the group of their last enrolment of the year, as in
/// <see cref="GetGroupResultsQuery"/>.</summary>
public sealed record WaitingYearResults(
    Guid AcademicYearId, string YearNameAr, string YearNameEn, Guid BranchId, Guid GroupId, string GroupNameAr, string GroupNameEn, int Count);

/// <summary>Where year results wait for approval, in the branches where the caller holds <c>results.approve</c>, of every year: the newest year first, then by
/// branch id, then by the code of the group.</summary>
public sealed record ListWaitingYearResultsQuery : IQuery<IReadOnlyList<WaitingYearResults>>;

/// <summary>Saves the year result of the enrolment's student and year, storing the calculated totals.
/// <c>Result</c> (Passed, PassedSecondSession, Repeat) defaults to Passed when every subject is passed, else Repeat.
/// Needs <c>results.approve</c> in the branch of the student now, or in the one where that year ended, as do approving and publishing.
/// Without <c>ExpectedVersion</c> it is the first save: refused as a conflict when a result is stored by then.</summary>
public sealed record SaveYearResultCommand(
    Guid EnrolmentId,
    decimal? ConductMark,
    string? AttendanceNote,
    string? Result,
    int? Session,
    string? GeneralNote,
    DateOnly? IssuedOn,
    uint? ExpectedVersion = null) : ICommand<YearResultItem>;

/// <summary>Refused as a conflict unless <c>ExpectedVersion</c> is that of the stored result, so nobody approves values that they have not seen.</summary>
public sealed record ApproveYearResultCommand(Guid EnrolmentId, uint? ExpectedVersion = null) : ICommand<YearResultItem>;

/// <summary>Makes an approved result visible to the parents. Takes the version as <see cref="ApproveYearResultCommand"/> does.</summary>
public sealed record PublishYearResultCommand(Guid EnrolmentId, uint? ExpectedVersion = null) : ICommand<YearResultItem>;

public sealed record TermResultPublished(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid TermId, Guid GradeSubjectId) : IIntegrationEvent;

public sealed record YearResultPublished(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid AcademicYearId) : IIntegrationEvent;
