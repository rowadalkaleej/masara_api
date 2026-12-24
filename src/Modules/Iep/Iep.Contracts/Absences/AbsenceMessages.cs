using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;

namespace Iep.Contracts.Absences;

/// <summary>A teacher's absence; <paramref name="EndDate"/> is included and equals the start date for a single day.</summary>
public sealed record AbsenceItem(Guid Id, Guid TeacherId, string TeacherName, string? TeacherNameEn, DateOnly StartDate, DateOnly EndDate);

/// <summary>The branch's absences by date; with <paramref name="From"/> or <paramref name="To"/> only those that touch the
/// period.</summary>
[RequiresPermission(IepPermissions.AbsencesManage)]
public sealed record ListAbsencesQuery(Guid BranchId, Guid? TeacherId, DateOnly? From, DateOnly? To)
    : IQuery<IReadOnlyList<AbsenceItem>>, IBranchScoped;

public sealed record AbsenceTeacher(Guid Id, string FullName, string? FullNameEn);

/// <summary>Who can be marked absent: the teachers of the branch, by name.</summary>
[RequiresPermission(IepPermissions.AbsencesManage)]
public sealed record ListAbsenceTeachersQuery(Guid BranchId, string? Search, int Page = 1, int PageSize = 20)
    : IQuery<PageResponse<AbsenceTeacher>>, IBranchScoped;

/// <summary>Without <paramref name="EndDate"/> the teacher is absent on the start date alone.</summary>
[RequiresPermission(IepPermissions.AbsencesManage)]
public sealed record MarkTeacherAbsentCommand(Guid BranchId, Guid TeacherId, DateOnly? StartDate, DateOnly? EndDate)
    : ICommand<AbsenceItem>, IRequiresActiveBranch;

[RequiresPermission(IepPermissions.AbsencesManage)]
public sealed record RemoveAbsenceCommand(Guid BranchId, Guid Id) : ICommand, IRequiresActiveBranch;
