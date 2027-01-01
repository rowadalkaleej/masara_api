using BuildingBlocks.Messaging;
using Iep.Contracts.Schedules;

namespace Iep.Contracts.Ieps;

// The day and the week of who holds sessions, over the students of ListMySessionsQuery. For who holds none, both are empty.

/// <summary>A session in the Today list.</summary>
/// <param name="Session">Its <c>CanStart</c> says whether it starts now: nothing of <paramref name="BlockedBy"/> is in the way.</param>
/// <param name="Room">Null for none.</param>
/// <param name="Order">The number that it has in its day. A suggestion only, and there can be gaps. Null for none.</param>
/// <param name="BlockedBy">Why it does not start now, each as the code of the refusal: <c>iep.sessions.student_busy</c>, <c>iep.sessions.teacher_busy</c> or
/// <c>iep.sessions.room_busy</c>, in this order.</param>
public sealed record TodaySession(
    IepStudent Student, Guid IepId, IepSession Session, ClassScheduleRoom? Room, int? Order, IReadOnlyList<string> BlockedBy);

/// <summary>A row of the Today list: one session, or the Planned sessions of one group, which are started together.</summary>
/// <param name="GroupId">Null for a single session. Those of the group that were started before are not in the row.</param>
/// <param name="Room">Null for none.</param>
/// <param name="Order">Of a group the one of its first session, like the place of the row.</param>
/// <param name="CanStart">The row starts now: every session of it does.</param>
/// <param name="BlockedBy">What is in the way of any of them, as on <see cref="TodaySession"/>. Of a group also <c>iep.sessions.not_yours</c>, when the caller may
/// not record all of its Planned sessions any more.</param>
/// <param name="Sessions">At least one.</param>
public sealed record TodayRow(
    Guid? GroupId, ClassScheduleRoom? Room, int? Order, bool CanStart, IReadOnlyList<string> BlockedBy, IReadOnlyList<TodaySession> Sessions);

/// <summary>A session that the caller started and that is still open.</summary>
/// <param name="RunningSince">As on <see cref="IepSessionRecord"/>, like <paramref name="IsLeftOpenTooLong"/>.</param>
/// <param name="GroupId">The same for the sessions of a group, also when the others are finished; null for none.</param>
public sealed record TodayOpenSession(
    IepStudent Student, Guid IepId, IepSession Session, DateTimeOffset? RunningSince, bool IsLeftOpenTooLong, Guid? GroupId);

/// <summary>The Today list of the caller.</summary>
/// <param name="Today">In the branch that the caller works in. Null for who holds no sessions.</param>
/// <param name="Left">How many <paramref name="Rows"/> there are: the N of "N sessions left". A group is one.</param>
/// <param name="Rows">The Planned sessions: those of today by priority and order, then those of earlier days, the oldest first, and last those whose student or
/// Room is busy now.</param>
/// <param name="Running">What the caller has running: nothing, one session, or several of one group.</param>
/// <param name="LeftOpen">Those that are left open too long, the longest first.</param>
/// <param name="Done">Those that are finished today: held today and Complete, or Not held and planned for today or marked today.</param>
public sealed record MyToday(
    DateOnly? Today, int Left, IReadOnlyList<TodayRow> Rows, IReadOnlyList<TodayOpenSession> Running, IReadOnlyList<TodayOpenSession> LeftOpen,
    IReadOnlyList<TodaySession> Done);

public sealed record GetMyTodayQuery : IQuery<MyToday>;

/// <summary>A session in the week of who holds it.</summary>
/// <param name="Position">Its number in their list of the day, from 1.</param>
/// <param name="GroupId">The same for the sessions of a group; null for none.</param>
public sealed record MyWeekSession(IepStudent Student, Guid IepId, IepSession Session, ClassScheduleRoom? Room, int Position, Guid? GroupId);

/// <param name="IsSchoolDay">Whether the branch has school on this day of the week, also when it is a day off.</param>
/// <param name="DayOffNameAr">Null when it is no day off. The same for <paramref name="DayOffNameEn"/>.</param>
/// <param name="Sessions">By position, whatever became of them.</param>
public sealed record MyWeekDay(DateOnly Date, bool IsSchoolDay, string? DayOffNameAr, string? DayOffNameEn, IReadOnlyList<MyWeekSession> Sessions);

/// <summary>The school week of the branch that the caller works in, with their sessions in any branch. For who holds no sessions it has no dates and no
/// days.</summary>
/// <param name="StartDate">The first school day of the week. <paramref name="EndDate"/> is the last one.</param>
/// <param name="Days">From the first school day to the last, and a free day before them when a session stands on it.</param>
public sealed record MyWeek(DateOnly? Today, DateOnly? StartDate, DateOnly? EndDate, IReadOnlyList<MyWeekDay> Days);

/// <param name="Week">Any day of it; null for today.</param>
public sealed record GetMyWeekQuery(DateOnly? Week) : IQuery<MyWeek>;
