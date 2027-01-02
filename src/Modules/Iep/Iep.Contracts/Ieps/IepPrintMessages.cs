using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

/// <summary>A week of the calendar on the printed IEP.</summary>
/// <param name="Number">From 1.</param>
/// <param name="StartDate">Its first school day in the branch. <paramref name="EndDate"/> is its last one.</param>
/// <param name="SchoolDays">How many days of it are school days and no days off. In the first week they count from the start of the IEP.</param>
/// <param name="DaysOff">The names of the days off among its school days, each once.</param>
/// <param name="IsInIep">False for a week after the last day of the IEP, which fills the calendar up to 20 weeks.</param>
public sealed record IepWeek(int Number, DateOnly StartDate, DateOnly EndDate, int SchoolDays, IReadOnlyList<DayOffName> DaysOff, bool IsInIep);

public sealed record DayOffName(string NameAr, string NameEn);

/// <summary>The weeks in which something is worked on, from the first to the last.</summary>
/// <param name="Id">Of the objective, the session service or the support service on the IEP.</param>
/// <param name="FirstWeek">Null when no week of the calendar has it, like <paramref name="LastWeek"/>.</param>
public sealed record IepWeekRow(Guid Id, IepText Name, int? FirstWeek, int? LastWeek);

/// <summary>The same for a session service.</summary>
/// <param name="Sessions">For each week of the calendar, in their order, how many of its sessions have a day in it. A weekend belongs to the week
/// that comes after it.</param>
public sealed record IepSessionWeekRow(Guid Id, IepText Name, int? FirstWeek, int? LastWeek, IReadOnlyList<int> Sessions);

/// <summary>The Ministry's calendar of weeks 1 to 20, worked out when it is asked for. That of a longer IEP goes on after week 20.</summary>
/// <param name="IsCut">The IEP is longer than the calendar can be.</param>
public sealed record IepCalendar(
    IReadOnlyList<IepWeek> Weeks, bool IsCut, IReadOnlyList<IepWeekRow> Objectives, IReadOnlyList<IepSessionWeekRow> SessionServices,
    IReadOnlyList<IepWeekRow> SupportServices);

/// <summary>Everything the printed page needs.</summary>
/// <param name="PrintedOn">The day in the branch of the student.</param>
/// <param name="Iep">What is part of the IEP: without medications, Pending objectives, suggestions and reviews. Nothing can be changed from it.</param>
/// <param name="Calendar">Null when the IEP was never activated, because then it has no dates.</param>
public sealed record IepPrint(DateOnly PrintedOn, IepPerson PrintedBy, IepItem Iep, IepCalendar? Calendar);

/// <summary>For who may change the IEP, in any status. A command, because each print is logged.</summary>
public sealed record PrintIepCommand(Guid Id) : ICommand<IepPrint>;

public sealed record IepPrintingItem(IepPerson PrintedBy, DateTimeOffset PrintedAt);

/// <summary>Who printed the IEP, the newest first. For Supervisors.</summary>
public sealed record ListIepPrintingsQuery(Guid Id) : IQuery<IReadOnlyList<IepPrintingItem>>;
