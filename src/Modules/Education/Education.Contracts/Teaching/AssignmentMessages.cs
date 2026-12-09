using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Education.Contracts.Teaching;

// Teachers plan T3: who teaches what. An assignment is a teacher (user) × a grade subject (or a class-teacher slot of a
// group) × branch × academic year, over a window of the organization's regular terms: from StartTermId until before EndTermId
// (null: to the end of the year).

public sealed record TeachingAssignmentItem(
    Guid Id,
    Guid UserId,
    string TeacherName,
    string? TeacherNameEn,
    Guid AcademicYearId,
    string Kind,
    Guid? GradeSubjectId,
    Guid? GradeId,
    Guid? SubjectId,
    Guid? GroupId,
    string Role,
    Guid? StartTermId,
    Guid? EndTermId,
    string? Note,
    bool IsRunning,
    uint Version);

/// <summary>The branch's assignments. <paramref name="TermId"/> keeps those that cover that term.</summary>
[RequiresPermission(EducationPermissions.AssignmentsView)]
public sealed record ListTeachingAssignmentsQuery(
    Guid BranchId, Guid? AcademicYearId, Guid? TermId, Guid? UserId, Guid? GradeId, Guid? SubjectId, Guid? GroupId, string? Kind)
    : IQuery<IReadOnlyList<TeachingAssignmentItem>>, IBranchScoped;

/// <summary><paramref name="Kind"/>: <c>Subject</c> (needs a grade subject, a group optional) or <c>ClassTeacher</c>
/// (needs a group, no subject). <paramref name="Role"/>: <c>Lead</c> or <c>CoTeacher</c>.</summary>
public sealed record TeachingAssignmentInput(
    Guid? UserId,
    Guid? AcademicYearId,
    string? Kind,
    Guid? GradeSubjectId,
    Guid? GroupId,
    string? Role,
    Guid? StartTermId,
    Guid? EndTermId,
    string? Note);

/// <summary>A saved assignment and the warnings it was saved with (for example outside the specialization when the
/// setting allows it).</summary>
public sealed record TeachingAssignmentSaved(TeachingAssignmentItem Assignment, IReadOnlyList<string> Warnings);

[RequiresPermission(EducationPermissions.AssignmentsManage)]
public sealed record CreateTeachingAssignmentCommand(Guid BranchId, TeachingAssignmentInput Input)
    : ICommand<TeachingAssignmentSaved>, IRequiresActiveBranch;

/// <summary>Changes the role, the note or the end term. Another teacher, grade subject or group is a new assignment.</summary>
[RequiresPermission(EducationPermissions.AssignmentsManage)]
public sealed record UpdateTeachingAssignmentCommand(Guid BranchId, Guid Id, string? Role, string? Note, Guid? EndTermId, uint? ExpectedVersion)
    : ICommand<TeachingAssignmentItem>, IBranchScoped;

/// <summary>The assignment no longer applies from <paramref name="TermId"/>. Ending it in the term it starts removes it.</summary>
[RequiresPermission(EducationPermissions.AssignmentsManage)]
public sealed record EndTeachingAssignmentCommand(Guid BranchId, Guid Id, Guid TermId)
    : ICommand<EndTeachingAssignmentResult>, IBranchScoped;

public sealed record EndTeachingAssignmentResult(bool Removed, TeachingAssignmentItem? Assignment);

/// <summary>Removes a mistake: only an assignment that starts in the current or a later term.</summary>
[RequiresPermission(EducationPermissions.AssignmentsManage)]
public sealed record DeleteTeachingAssignmentCommand(Guid BranchId, Guid Id) : ICommand, IBranchScoped;

/// <summary>Copies the assignments that run to the end of <paramref name="FromAcademicYearId"/> (or the chosen ones) to
/// the first term of <paramref name="ToAcademicYearId"/>; groups are matched by code.</summary>
[RequiresPermission(EducationPermissions.AssignmentsManage)]
public sealed record CopyTeachingAssignmentsCommand(Guid BranchId, Guid FromAcademicYearId, Guid ToAcademicYearId, IReadOnlyList<Guid>? Ids)
    : ICommand<CopyTeachingAssignmentsResult>, IRequiresActiveBranch;

public sealed record CopyTeachingAssignmentsResult(int Created, IReadOnlyList<CopyTeachingAssignmentSkip> Skipped);

public sealed record CopyTeachingAssignmentSkip(Guid Id, string Reason);

public sealed record CoverageTeacher(Guid AssignmentId, Guid UserId, string FullName, string? FullNameEn, bool StillTeacher);

/// <summary>One slot: a grade subject for a group (or the whole grade when it has no group), or a group's class
/// teacher. <paramref name="Lead"/> null means unassigned.</summary>
public sealed record CoverageRow(
    string Kind, Guid? GradeSubjectId, Guid? GradeId, Guid? SubjectId, Guid? GroupId, CoverageTeacher? Lead, IReadOnlyList<CoverageTeacher> CoTeachers);

public sealed record TeachingCoverage(Guid AcademicYearId, Guid? TermId, int Unassigned, IReadOnlyList<CoverageRow> Rows);

/// <summary>Grade subjects in force in the term of the grades the branch teaches (a group of that grade, or an existing
/// assignment) × the year's groups, with their lead and co-teachers. Defaults: the active year and the current term.</summary>
[RequiresPermission(EducationPermissions.AssignmentsView)]
public sealed record GetTeachingCoverageQuery(Guid BranchId, Guid? AcademicYearId, Guid? TermId, Guid? ProgramId)
    : IQuery<TeachingCoverage>, IBranchScoped;
