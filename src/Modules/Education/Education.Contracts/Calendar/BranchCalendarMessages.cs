using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Education.Contracts.Calendar;

/// <summary>A branch's school days (<c>Sunday</c>…<c>Saturday</c>, from Sunday) and school day length in minutes; null while no
/// Supervisor has set it.</summary>
public sealed record BranchCalendarSettingsDetails(IReadOnlyList<string> SchoolDays, int? SchoolDayMinutes, uint Version);

[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record GetBranchCalendarSettingsQuery(Guid BranchId) : IQuery<BranchCalendarSettingsDetails>, IBranchScoped;

[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record SetSchoolDaysCommand(Guid BranchId, IReadOnlyList<string>? Days, uint? ExpectedVersion)
    : ICommand<BranchCalendarSettingsDetails>, IRequiresActiveBranch;

[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record SetSchoolDayLengthCommand(Guid BranchId, int? Minutes, uint? ExpectedVersion)
    : ICommand<BranchCalendarSettingsDetails>, IRequiresActiveBranch;

/// <summary>A named Day off; <paramref name="EndDate"/> is included and equals the start date for a single day.</summary>
public sealed record DayOffItem(Guid Id, string Name, DateOnly StartDate, DateOnly EndDate);

/// <summary>The branch's days off by date; with <paramref name="From"/> or <paramref name="To"/> only those that touch the
/// period.</summary>
[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record ListDaysOffQuery(Guid BranchId, DateOnly? From, DateOnly? To) : IQuery<IReadOnlyList<DayOffItem>>, IBranchScoped;

/// <summary>Without <paramref name="EndDate"/> the Day off is the start date alone.</summary>
[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record AddDayOffCommand(Guid BranchId, string? Name, DateOnly? StartDate, DateOnly? EndDate)
    : ICommand<DayOffItem>, IRequiresActiveBranch;

[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record RemoveDayOffCommand(Guid BranchId, Guid Id) : ICommand, IRequiresActiveBranch;
