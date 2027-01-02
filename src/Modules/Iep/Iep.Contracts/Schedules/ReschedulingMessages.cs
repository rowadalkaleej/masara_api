using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Iep.Contracts.Ieps;

namespace Iep.Contracts.Schedules;

/// <summary>Why the day of a session can no longer hold.</summary>
/// <param name="Code"><c>DayOff</c>, <c>StaffAbsent</c>, <c>AfterEnd</c> (its IEP ends before it), <c>StaffLeft</c> (who holds it has no access to the student any
/// more) or <c>DayFull</c> (it came to another provider, and with it their day or that of its Room is longer than the school day).</param>
/// <param name="DayOffNameAr">Only of a Day off. The same for <paramref name="DayOffNameEn"/>.</param>
public sealed record ReschedulingReasonItem(string Code, string? DayOffNameAr, string? DayOffNameEn);

/// <summary>A Planned session that needs rescheduling. It stays on its day until a Supervisor decides, or until the last of its reasons is over.</summary>
/// <param name="Teacher">Who holds it.</param>
/// <param name="Reasons">At least one.</param>
/// <param name="WaitingSince">The day on which the first of the reasons came to be; null when nothing says it.</param>
/// <param name="Version">Of the session, for the decision.</param>
public sealed record ReschedulingItem(
    Guid SessionId, Guid IepId, IepStudent Student, IepEntry Service, DateOnly Day, string Priority, int Minutes, IepPerson Teacher,
    IReadOnlyList<ReschedulingReasonItem> Reasons, DateOnly? WaitingSince, uint Version);

/// <summary>Somebody else who can hold the session on the day that it has.</summary>
/// <param name="IsProvider">It is their own session: the substitute is taken off.</param>
/// <param name="Refusal">Null when they can on that day.</param>
public sealed record ReschedulingTeacher(IepPerson Person, bool IsProvider, ClassScheduleRefusal? Refusal);

/// <summary>What can be done with one of them, beside marking it as Not held.</summary>
/// <param name="StartDate">The first school day of the week that <paramref name="Days"/> are of. <paramref name="EndDate"/> is the last one.</param>
/// <param name="Teachers">The rest of the care team by name, and before them the provider when they can. Empty when nobody can hold it on its day: on a Day off and
/// after the end of the IEP.</param>
/// <param name="Holders">Who can hold it on another day, the provider first. Empty while who holds it has access to the student: then it stays with them.</param>
/// <param name="HolderId">Whom the days are for. Null while nobody was chosen among <paramref name="Holders"/> and the provider is not one of them: then there are no
/// days.</param>
/// <param name="SuggestedDay">Null when there is none in this week.</param>
/// <param name="Days">For the session with the Room that it has.</param>
public sealed record ReschedulingChoice(
    Guid SessionId, IReadOnlyList<ReschedulingTeacher> Teachers, DateOnly StartDate, DateOnly EndDate, IReadOnlyList<IepPerson> Holders, Guid? HolderId,
    DateOnly? SuggestedDay, IReadOnlyList<ClassScheduleDayChoice> Days);

/// <summary>By priority, High first, and in each by day.</summary>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record ListSessionsToRescheduleQuery(Guid BranchId) : IQuery<IReadOnlyList<ReschedulingItem>>, IBranchScoped;

/// <param name="Week">Any day of the week to choose a day from; null for the week in which the session stands.</param>
/// <param name="HolderId">One of the <see cref="ReschedulingChoice.Holders"/>; null for the provider.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record GetReschedulingChoiceQuery(Guid BranchId, Guid SessionId, DateOnly? Week, Guid? HolderId) : IQuery<ReschedulingChoice>, IBranchScoped;
