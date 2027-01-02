using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Education.Contracts.Calendar;

/// <summary>A branch's school days (<c>sunday</c>…<c>saturday</c> in the API, from Sunday) and school day length in minutes;
/// null while no Supervisor has set it.</summary>
public sealed record BranchCalendarSettingsDetails(IReadOnlyList<DayOfWeek> SchoolDays, int? SchoolDayMinutes, uint Version);

[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record GetBranchCalendarSettingsQuery(Guid BranchId) : IQuery<BranchCalendarSettingsDetails>, IBranchScoped;

/// <summary><paramref name="Days"/> are <c>sunday</c>…<c>saturday</c>, in any case and order; at least one.</summary>
[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record SetSchoolDaysCommand(Guid BranchId, IReadOnlyList<string>? Days, uint? ExpectedVersion)
    : ICommand<BranchCalendarSettingsDetails>, IRequiresActiveBranch;

[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record SetSchoolDayLengthCommand(Guid BranchId, int? Minutes, uint? ExpectedVersion)
    : ICommand<BranchCalendarSettingsDetails>, IRequiresActiveBranch;

/// <summary>A Day off with its two names; <paramref name="EndDate"/> is included and equals the start date for a single day.</summary>
public sealed record DayOffItem(Guid Id, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, uint Version);

/// <summary>The branch's days off by date; with <paramref name="From"/> or <paramref name="To"/> only those that touch the
/// period.</summary>
[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record ListDaysOffQuery(Guid BranchId, DateOnly? From, DateOnly? To) : IQuery<IReadOnlyList<DayOffItem>>, IBranchScoped;

/// <summary>Both names are required. Without <paramref name="EndDate"/> the Day off is the start date alone.</summary>
[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record AddDayOffCommand(Guid BranchId, string? NameAr, string? NameEn, DateOnly? StartDate, DateOnly? EndDate)
    : ICommand<DayOffItem>, IRequiresActiveBranch;

/// <summary>The same rules as for <see cref="AddDayOffCommand"/>.</summary>
[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record UpdateDayOffCommand(
    Guid BranchId, Guid Id, string? NameAr, string? NameEn, DateOnly? StartDate, DateOnly? EndDate, uint? ExpectedVersion)
    : ICommand<DayOffItem>, IRequiresActiveBranch;

[RequiresPermission(EducationPermissions.BranchCalendarManage)]
public sealed record RemoveDayOffCommand(Guid BranchId, Guid Id) : ICommand, IRequiresActiveBranch;

/// <summary><see cref="By"/> added a Day off to a branch, from <see cref="StartDate"/> to <see cref="EndDate"/>, both included. A handler asks
/// <see cref="IBranchCalendar"/> what the days are now: it can have been changed or removed since.</summary>
public sealed record DayOffAdded(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid BranchId, Guid DayOffId, DateOnly StartDate, DateOnly EndDate, Guid? By) : IIntegrationEvent;

/// <summary><see cref="By"/> gave a Day off other dates: until then it was from <see cref="StartDateBefore"/> to <see cref="EndDateBefore"/>. Other names alone raise
/// nothing. A handler asks <see cref="IBranchCalendar"/> as for <see cref="DayOffAdded"/>.</summary>
public sealed record DayOffDatesChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid BranchId, Guid DayOffId, DateOnly StartDateBefore, DateOnly EndDateBefore, DateOnly StartDate, DateOnly EndDate,
    Guid? By) : IIntegrationEvent;
