using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Students.Contracts.Enrolments;

// Students plan ST3: enrolment in a group (S11), moves between groups, withdrawal and transfer between branches.

public sealed record EnrolmentItem(
    Guid Id,
    Guid StudentId,
    Guid AcademicYearId,
    Guid BranchId,
    string? BranchNameAr,
    string? BranchNameEn,
    Guid GradeId,
    string? GradeNameAr,
    string? GradeNameEn,
    Guid GroupId,
    string? GroupNameAr,
    string? GroupNameEn,
    Guid? ProgramId,
    string? ProgramNameAr,
    string? ProgramNameEn,
    Guid StartTermId,
    string? StartTermNameAr,
    string? StartTermNameEn,
    Guid? EndTermId,
    string? EndTermNameAr,
    string? EndTermNameEn,
    string? StudySystem,
    string Status,
    uint Version);

/// <summary>Enrolment: <paramref name="StartTermId"/> defaults to the year's current term (or its first).</summary>
public sealed record EnrolmentInput(Guid? AcademicYearId, Guid? GradeId, Guid? GroupId, Guid? ProgramId, Guid? StartTermId, string? StudySystem);

public sealed record ListEnrolmentsQuery(Guid StudentId) : IQuery<IReadOnlyList<EnrolmentItem>>;

public sealed record EnrolStudentCommand(Guid StudentId, EnrolmentInput Input) : ICommand<EnrolmentItem>;

/// <summary>Moves to another group (and grade or programme) from <paramref name="FromTermId"/>: the current row ends
/// at the term before; in the row's first term the row is corrected instead.</summary>
public sealed record MoveEnrolmentCommand(Guid EnrolmentId, Guid? GroupId, Guid? GradeId, Guid? ProgramId, Guid? FromTermId) : ICommand<EnrolmentItem>;

/// <summary>Withdraws the student: the enrolment ends at <paramref name="LastTermId"/> (the current term by default).</summary>
public sealed record WithdrawEnrolmentCommand(Guid EnrolmentId, Guid? LastTermId) : ICommand<EnrolmentItem>;

/// <summary>Moves the student to another branch of the organization (Platform permission <c>students.transfer</c>).</summary>
public sealed record TransferStudentCommand(Guid StudentId, Guid ToBranchId, Guid? FromTermId, Guid? GradeId, Guid? GroupId, Guid? ProgramId)
    : ICommand<EnrolmentItem>;

/// <summary>The groups of the branch in a year, for the enrolment picker.</summary>
public sealed record EnrolmentGroupOption(Guid Id, string Code, string NameAr, string NameEn, Guid? GradeId, Guid? ProgramId, string Status, int Capacity, int Enrolled);

[RequiresPermission(StudentsPermissions.EnrolmentsManage)]
public sealed record ListEnrolmentGroupsQuery(Guid BranchId, Guid AcademicYearId) : IQuery<IReadOnlyList<EnrolmentGroupOption>>, IBranchScoped;

public sealed record StudentEnrolled(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid EnrolmentId) : IIntegrationEvent;

public sealed record StudentMoved(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid EnrolmentId, Guid? FromBranchId, Guid ToBranchId) : IIntegrationEvent;

public sealed record StudentWithdrawn(Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentId, Guid EnrolmentId) : IIntegrationEvent;
