using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Iep.Contracts.Ieps;

/// <summary>A session of an IEP. It has a day at most, and never a clock time.</summary>
/// <param name="SessionServiceId">The session service on the IEP. <paramref name="Service"/> is its entry of the catalog.</param>
/// <param name="Number">Its place in the service: the 3 of "Session 3 of 24". A recorded one keeps it when the total goes below it.</param>
/// <param name="Total">The total sessions of the service: the 24.</param>
/// <param name="Minutes">How long it is planned to be.</param>
/// <param name="PlannedDate">Null while it has no day.</param>
/// <param name="HeldDate">The day it really took place, which can be another one than the planned date. Null while nobody said it, and of a Draft that the
/// caller may not read.</param>
/// <param name="Status"><c>Planned</c>, <c>Draft</c>, <c>Incomplete</c>, <c>Complete</c> or <c>NotHeld</c>.</param>
/// <param name="Priority"><c>High</c>, <c>Normal</c> or <c>Low</c>.</param>
/// <param name="Provider">Whose session it is, also while a substitute holds it.</param>
/// <param name="Substitute">Who holds it in place of the provider; null for nobody.</param>
/// <param name="NotHeld">Only of a <c>NotHeld</c> one.</param>
/// <param name="IsEnteredLate">It was signed more than 7 days after it was held.</param>
/// <param name="NeedsRecording">It is Planned on an Active IEP, and its planned date has passed.</param>
/// <param name="IsUnfinished">It was a Draft or Incomplete when its IEP ended.</param>
/// <param name="HasWaitingChange">Somebody proposed a change of it, and nobody decided yet.</param>
/// <param name="IsHiddenFromGuardian">A Supervisor keeps this one from the guardians.</param>
/// <param name="IsReadByGuardian">The guardians can read it now: the IEP shows them its sessions, this one is not hidden, and it is Complete or Not
/// held.</param>
/// <param name="IsMine">The caller holds it: as its provider while it has no substitute, or as the substitute.</param>
/// <param name="CanStart">The caller starts it: it is Planned, on an Active IEP. The start itself still looks whether the student, who holds the session and
/// its Room are free. Only <see cref="GetMyTodayQuery"/> says that before.</param>
/// <param name="CanEnterAsHeld">The caller enters it as already held: the same, and its planned day is not still to come.</param>
/// <param name="CanRecord">The caller records it: it is a Draft or Incomplete, on an Active IEP.</param>
/// <param name="CanSetBack">The caller makes a Not held one Planned again.</param>
/// <param name="CanChange">The caller changes a Complete one at once.</param>
/// <param name="CanPropose">The caller proposes a change of a Complete one, for a Supervisor to decide on.</param>
/// <param name="CanDecide">The caller accepts or rejects the change that waits.</param>
/// <param name="CanSetGuardianView">The caller hides it from the guardians or shows it, also once the IEP ended.</param>
/// <param name="Version">Of the session alone. That of the IEP does not move with it.</param>
public sealed record IepSession(
    Guid Id, Guid SessionServiceId, IepEntry Service, int Number, int? Total, IepPerson Provider, IepPerson? Substitute, int Minutes, DateOnly? PlannedDate,
    DateOnly? HeldDate, string Status, string Priority, IepSessionNotHeld? NotHeld, bool IsEnteredLate, bool NeedsRecording, bool IsUnfinished,
    bool HasWaitingChange, bool IsHiddenFromGuardian, bool IsReadByGuardian, bool IsMine, bool CanStart, bool CanEnterAsHeld, bool CanRecord,
    bool CanMarkNotHeld, bool CanSetBack, bool CanSetSubstitute, bool CanChange, bool CanPropose, bool CanDecide, bool CanSetGuardianView, uint Version);

/// <param name="IsSchoolDay">Whether the branch has school on this day of the week, also when it is a day off.</param>
/// <param name="DayOffNameAr">Null when it is no day off. The same for <paramref name="DayOffNameEn"/>.</param>
/// <param name="Sessions">By the name of the service, and then by number.</param>
public sealed record IepSessionDay(DateOnly Date, bool IsSchoolDay, string? DayOffNameAr, string? DayOffNameEn, IReadOnlyList<IepSession> Sessions);

/// <summary>How many sessions a session service has.</summary>
/// <param name="Id">The session service on the IEP.</param>
/// <param name="Total">Its total sessions.</param>
/// <param name="Sessions">How many there are. It is another number than the total only when the service has ended, when more are
/// recorded, or when the start of one of these was undone since.</param>
/// <param name="Held">How many are Complete: the 18 of "held 18 of 24". Those that were not held are in the total.</param>
/// <param name="CanAddSession">The caller adds an extra one.</param>
public sealed record IepServiceSessions(
    Guid Id, IepEntry Service, IepPerson Provider, int? Total, int Sessions, int WithDay, int WithoutDay, int Held, bool HasEnded, bool CanAddSession);

/// <summary>A proposed change of a Complete session that waits for a Supervisor, or a proposal to remove a file of a signed one.</summary>
/// <param name="ChangeId">Of the removal when it is about a file.</param>
/// <param name="Service">That of the session, like the number and the held date.</param>
/// <param name="HeldDate">As it counts now, also when the change is about it. Null when an Incomplete session has none.</param>
/// <param name="By">Who proposed it.</param>
/// <param name="IsOfFile">It is about a file.</param>
public sealed record IepWaitingChange(
    Guid SessionId, Guid ChangeId, IepEntry Service, int Number, DateOnly? HeldDate, IepPerson By, DateTimeOffset At, bool IsOfFile);

/// <summary>One school week of the sessions of an IEP. An IEP that was never activated has no week, no days and no services.</summary>
/// <param name="StartDate">The first school day of the week in the branch. <paramref name="EndDate"/> is the last one.</param>
/// <param name="Days">Every day from the first to the last, and a free day before them when a session has it.</param>
/// <param name="Services">In the order of the IEP: those that run first.</param>
/// <param name="WaitingChanges">Of the whole IEP, whatever the week, the oldest first.</param>
/// <param name="CanSetDays">The caller sets, changes and clears the days of Planned sessions.</param>
public sealed record IepSessionWeek(
    DateOnly? StartDate, DateOnly? EndDate, IReadOnlyList<IepSessionDay> Days, IReadOnlyList<IepServiceSessions> Services,
    IReadOnlyList<IepWaitingChange> WaitingChanges, bool CanSetDays);

/// <summary>The school week that holds this day, for whoever reads the IEP.</summary>
/// <param name="Week">Any day; null for today. A day before the IEP gives its first week, and one after it its last.</param>
public sealed record GetIepSessionsQuery(Guid Id, DateOnly? Week) : IQuery<IepSessionWeek>;

/// <summary>The sessions of one service that have no day, by number, for the same callers.</summary>
public sealed record ListUndatedSessionsQuery(Guid Id, Guid SessionServiceId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<IepSession>>;

/// <summary>One more session for a service of an Active IEP, whose total grows with it.</summary>
public sealed record AddExtraSessionCommand(Guid Id, Guid SessionServiceId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Sets, changes or clears the day of a Planned session.</summary>
/// <param name="PlannedDate">Null for none.</param>
/// <param name="HolderId">Who holds it on another day: the provider of the service, or somebody else of the care team as a substitute. Null for no other person than
/// it has.</param>
/// <param name="ExpectedVersion">That of the session.</param>
public sealed record SetPlannedDateCommand(Guid SessionId, DateOnly? PlannedDate, Guid? HolderId, uint? ExpectedVersion) : ICommand<IepSession>;

/// <summary>The caller's sessions with one student.</summary>
/// <param name="Sessions">How many of the Active IEP the caller holds, those as a substitute included.</param>
/// <param name="WithoutDay">How many of them are Planned and have no day.</param>
/// <param name="WithDay">How many of them are Planned and have a day, also one that has passed.</param>
/// <param name="Next">The first of the latter: from today on by day, and then the earlier ones. There can be more than are sent.</param>
/// <param name="NextWithoutDay">Of each service the first Planned one without a day, by the name of the service.</param>
public sealed record MyStudentSessions(
    IepStudent Student, Guid IepId, int Sessions, int WithoutDay, int WithDay, IReadOnlyList<IepSession> Next, IReadOnlyList<IepSession> NextWithoutDay);

/// <summary>The students on whose care team the caller is with access now, by name, when the caller holds sessions with them on an Active IEP.</summary>
public sealed record ListMySessionsQuery(int Page = 1, int PageSize = 20, string? Sort = null) : IQuery<PageResponse<MyStudentSessions>>;
