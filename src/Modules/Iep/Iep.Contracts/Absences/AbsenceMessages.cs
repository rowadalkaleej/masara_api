using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;

namespace Iep.Contracts.Absences;

/// <summary>The absence of a teacher or a specialist, either of them named by <paramref name="TeacherId"/>;
/// <paramref name="EndDate"/> is included and equals the start date for a single day.</summary>
public sealed record AbsenceItem(Guid Id, Guid TeacherId, string TeacherName, string? TeacherNameEn, DateOnly StartDate, DateOnly EndDate);

/// <summary>The branch's absences by date; with <paramref name="From"/> or <paramref name="To"/> only those that touch the
/// period.</summary>
[RequiresPermission(IepPermissions.AbsencesManage)]
public sealed record ListAbsencesQuery(Guid BranchId, Guid? TeacherId, DateOnly? From, DateOnly? To)
    : IQuery<IReadOnlyList<AbsenceItem>>, IBranchScoped;

public sealed record AbsenceTeacher(Guid Id, string FullName, string? FullNameEn);

/// <summary>Who can be marked absent: the teachers and the specialists of the branch, by name.</summary>
[RequiresPermission(IepPermissions.AbsencesManage)]
public sealed record ListAbsenceTeachersQuery(Guid BranchId, string? Search, int Page = 1, int PageSize = 20, string? Sort = null)
    : IQuery<PageResponse<AbsenceTeacher>>, IBranchScoped;

/// <summary><paramref name="TeacherId"/> is a teacher or a specialist of the branch. Without <paramref name="EndDate"/>
/// they are absent on the start date alone. Refused when it shares a day with another absence of theirs in the branch.</summary>
[RequiresPermission(IepPermissions.AbsencesManage)]
public sealed record MarkTeacherAbsentCommand(Guid BranchId, Guid TeacherId, DateOnly? StartDate, DateOnly? EndDate)
    : ICommand<AbsenceItem>, IRequiresActiveBranch;

[RequiresPermission(IepPermissions.AbsencesManage)]
public sealed record RemoveAbsenceCommand(Guid BranchId, Guid Id) : ICommand, IRequiresActiveBranch;

/// <summary><see cref="By"/> marked a teacher or a specialist absent in a branch, from <see cref="StartDate"/> to <see cref="EndDate"/>, both included.</summary>
public sealed record TeacherMarkedAbsent(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid BranchId, Guid AbsenceId, Guid TeacherId, DateOnly StartDate, DateOnly EndDate, Guid? By)
    : IIntegrationEvent;
