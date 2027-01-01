using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Iep.Contracts.Ieps;

namespace Iep.Contracts.Schedules;

/// <summary>Where the Class Schedule of a week stands.</summary>
/// <param name="StartDate">The first school day of the week. <paramref name="EndDate"/> is the last one.</param>
/// <param name="Today">In the branch.</param>
/// <param name="IsOver">The last school day is before today, so nothing changes any more.</param>
/// <param name="State"><c>None</c> until something is placed or the week is copied or filled, then <c>Draft</c>, then <c>Approved</c>.</param>
/// <param name="Version">For the approval. Null while there is none.</param>
/// <param name="SchoolDayMinutes">Null while the branch has not set it. Then no day is ever full.</param>
/// <param name="NextStep"><c>CopyPreviousWeek</c>, <c>Fill</c>, <c>ChooseDays</c> or <c>Approve</c>. Null when the week is over, and when it is approved with
/// nothing left to place.</param>
public sealed record ClassScheduleHeader(
    DateOnly StartDate, DateOnly EndDate, DateOnly Today, bool IsOver, string State, uint? Version, IepPerson? ApprovedBy, DateTimeOffset? ApprovedAt,
    int? SchoolDayMinutes, string? NextStep);

/// <param name="IsSchoolDay">Whether the branch has school on this day of the week, also when it is a day off.</param>
/// <param name="DayOffNameAr">Null when it is no day off. The same for <paramref name="DayOffNameEn"/>.</param>
/// <param name="IsPast">It is before today, so nothing is put on it.</param>
public sealed record ClassScheduleDay(DateOnly Date, bool IsSchoolDay, string? DayOffNameAr, string? DayOffNameEn, bool IsPast);

/// <summary>A session service of the student's Active IEP.</summary>
/// <param name="Id">The session service on the IEP. <paramref name="Service"/> is its entry of the catalog.</param>
/// <param name="Substitute">Who holds the next session in place of the provider; null for nobody.</param>
/// <param name="Left">How many are still to place this week, by the sessions per week. More can be placed.</param>
/// <param name="HasNext">There is a Planned session without a day and without a place.</param>
public sealed record ClassScheduleService(
    Guid Id, IepEntry Service, IepPerson Teacher, IepPerson? Substitute, int Minutes, int PerWeek, int Left, bool HasNext);

/// <param name="GradeId">Null for a student without a class, like the class and the programme.</param>
/// <param name="Services">Empty for one without an Active IEP, who is here because of a session in the week.</param>
public sealed record ClassScheduleStudent(
    Guid Id, string StudentNumber, string FullNameAr, string? FullNameEn, Guid? GradeId, IepText? Class, Guid? ProgramId,
    IReadOnlyList<ClassScheduleService> Services);

/// <param name="IsActive">A deactivated one is still named where a session has it.</param>
public sealed record ClassScheduleRoom(Guid Id, string Name, bool IsActive);

/// <summary>A session in the week.</summary>
/// <param name="Service">The entry of the catalog.</param>
/// <param name="Number">Its place in the service.</param>
/// <param name="Status">Only a <c>Planned</c> one changes.</param>
/// <param name="Day">The planned date, or the held date of one that never had a planned date.</param>
/// <param name="Position">Its number in the list of the teacher's day, from 1.</param>
/// <param name="TeacherId">Who holds it.</param>
/// <param name="IsDraft">The draft of the Class Schedule puts it there. Else it is in force.</param>
/// <param name="CanChange">It gets another day of the week, another Room or another priority. One that stands on a day before today only gets a later day.
/// </param>
/// <param name="CanRemove">It is taken out of the week.</param>
/// <param name="Problem">Only of a draft: the code of the refusal that it would get now; null when there is none.</param>
/// <param name="IsGroupService">Its service is marked as group, so it can be in a group.</param>
/// <param name="GroupId">The same for the sessions of a group, which the teacher runs together; null for none.</param>
/// <param name="Version">For its next change.</param>
public sealed record ClassScheduleItem(
    Guid SessionId, Guid SessionServiceId, IepEntry Service, Guid StudentId, int Number, string Status, DateOnly Day, ClassScheduleRoom? Room, string Priority,
    int Position, Guid TeacherId, bool IsSubstitute, int Minutes, bool IsDraft, bool CanChange, bool CanRemove, string? Problem, bool IsGroupService,
    Guid? GroupId, uint Version);

/// <param name="Sessions">Those that were Not held do not count, here and in the minutes.</param>
/// <param name="Minutes">A group counts once, with its longest session.</param>
public sealed record ClassScheduleTeacherDay(DateOnly Date, int Sessions, int Minutes, bool IsAbsent);

/// <summary>Who holds a session of the week or gives a service of one of its students, with each day of the week.</summary>
public sealed record ClassScheduleTeacher(Guid Id, string FullName, string? FullNameEn, IReadOnlyList<ClassScheduleTeacherDay> Days);

public sealed record ClassScheduleGroup(Guid Id, string NameAr, string NameEn);

/// <summary>The whole week of a branch. The page filters it by itself.</summary>
/// <param name="Days">From the first school day to the last, and a free day before them when a session stands on it.</param>
/// <param name="Students">Those with an Active IEP that has a session service, and who else has a session in the week, by name.</param>
/// <param name="Items">By day, by teacher and by position.</param>
/// <param name="Grades">Those of the students, in the order of the structure. So are the <paramref name="Programs"/>.</param>
/// <param name="Rooms">Those that can be chosen.</param>
public sealed record ClassScheduleWeek(
    ClassScheduleHeader Schedule, IReadOnlyList<ClassScheduleDay> Days, IReadOnlyList<ClassScheduleStudent> Students, IReadOnlyList<ClassScheduleItem> Items,
    IReadOnlyList<ClassScheduleTeacher> Teachers, IReadOnlyList<ClassScheduleGroup> Grades, IReadOnlyList<ClassScheduleGroup> Programs,
    IReadOnlyList<RoomSummary> Rooms);

/// <summary>What a change of one session or of one order leaves: everything of the week that can be another by it.</summary>
/// <param name="VersionBefore">That of the Class Schedule before this change; null when there was none. When the caller has another one, somebody else changed the
/// week too, and this answer does not have what they changed.</param>
/// <param name="Item">The session that changed; null when it left the week, and of an order.</param>
/// <param name="Around">The other sessions on the days concerned that share the teacher, the student or the Room with it: their position, their version or
/// their problem can be another. Of an order it is the whole day of the teacher.</param>
/// <param name="Student">With what is left of each service; null of an order.</param>
/// <param name="Teachers">Those concerned, with their days.</param>
public sealed record ClassScheduleEdit(
    ClassScheduleHeader Schedule, uint? VersionBefore, ClassScheduleItem? Item, IReadOnlyList<ClassScheduleItem> Around, ClassScheduleStudent? Student,
    IReadOnlyList<ClassScheduleTeacher> Teachers);

/// <summary>Why a session does not get a day.</summary>
/// <param name="Code">That of the error.</param>
/// <param name="DayOffNameAr">Only of a day off. The same for <paramref name="DayOffNameEn"/>.</param>
public sealed record ClassScheduleRefusal(string Code, string? DayOffNameAr, string? DayOffNameEn);

/// <param name="Refusal">Null when the session can stand there.</param>
/// <param name="FullRoomIds">The Rooms in which it would not fit on that day.</param>
public sealed record ClassScheduleDayChoice(DateOnly Date, ClassScheduleRefusal? Refusal, IReadOnlyList<Guid> FullRoomIds);

/// <summary>The days of the week for one session.</summary>
/// <param name="Number">Of the session: the one that stands in the week, or the one that would be placed next.</param>
public sealed record ClassScheduleChoice(Guid SessionServiceId, Guid SessionId, int Number, IReadOnlyList<ClassScheduleDayChoice> Days);

/// <summary>A session of the week that is still to place. Its student, its teacher and its minutes are in the week.</summary>
/// <param name="SuggestedDay">Only shown: placing it is another request. Null when there is none, also when only days fit that are never suggested.</param>
/// <param name="Days">For the session that would be placed next, once those of the same service before it in the list are on their suggested days.</param>
public sealed record ClassScheduleToPlace(Guid SessionServiceId, DateOnly? SuggestedDay, IReadOnlyList<ClassScheduleDayChoice> Days);

/// <summary>What copying the week before, or filling a week with suggested days, leaves.</summary>
/// <param name="Placed">How many sessions got a day.</param>
/// <param name="NotPlaced">How many are still to place.</param>
public sealed record ClassSchedulePlanned(ClassScheduleWeek Week, int Placed, int NotPlaced);

/// <summary>A session that is in a group with another one, or could be.</summary>
/// <param name="Room">Null for none.</param>
/// <param name="GroupId">The group that it is in now, which it would leave; null for none.</param>
/// <param name="Version">For its change.</param>
public sealed record ClassScheduleGroupSession(
    Guid SessionId, IepStudent Student, IepEntry Service, int Number, int Minutes, ClassScheduleRoom? Room, Guid? GroupId, uint Version);

/// <summary>The group of a session, as it is and as it can grow.</summary>
/// <param name="GroupId">Null while it is in none.</param>
/// <param name="Members">The others of the group.</param>
/// <param name="CanJoin">Those that can come to it now. Empty for a session whose service is not marked as group.</param>
public sealed record ClassScheduleGroupChoice(
    Guid? GroupId, IReadOnlyList<ClassScheduleGroupSession> Members, IReadOnlyList<ClassScheduleGroupSession> CanJoin);

/// <param name="Sessions">Those in force. Those that were Not held do not count.</param>
public sealed record ClassScheduleMonthDay(DateOnly Date, bool IsSchoolDay, string? DayOffNameAr, string? DayOffNameEn, int Sessions);

/// <param name="DraftPlaces">How many sessions the draft of the week places. They are in no count of a day.</param>
public sealed record ClassScheduleMonthWeek(DateOnly StartDate, DateOnly EndDate, string State, bool IsOver, int DraftPlaces);

/// <param name="Days">Each date of the month.</param>
/// <param name="Weeks">Each week that has a day in the month.</param>
public sealed record ClassScheduleMonth(DateOnly Today, IReadOnlyList<ClassScheduleMonthDay> Days, IReadOnlyList<ClassScheduleMonthWeek> Weeks);

/// <param name="Room">The name that it had; null for none.</param>
public sealed record ClassScheduleLoggedPlan(DateOnly? Day, string? Room, string Priority);

/// <summary>A change of an approved week.</summary>
/// <param name="Kind"><c>Placed</c>, <c>Changed</c>, <c>Removed</c>, <c>OrderChanged</c>, <c>Grouped</c> (it came into a group), <c>Ungrouped</c> (it is in
/// none any more, on the same day) or <c>TeacherChanged</c> (somebody else holds it, on the same day).</param>
/// <param name="Teacher">Who held the session after it, or whose day got another order.</param>
/// <param name="OrderedDay">Only of another order. Then the rest is null.</param>
/// <param name="Service">With the name it had.</param>
/// <param name="TeacherBefore">Who held it before; null when it is the same person.</param>
public sealed record ClassScheduleChangeItem(
    Guid Id, string Kind, IepPerson By, DateTimeOffset At, IepPerson Teacher, DateOnly? OrderedDay, Guid? SessionId, IepStudent? Student, IepText? Service,
    int? Number, ClassScheduleLoggedPlan? Before, ClassScheduleLoggedPlan? After, IepPerson? TeacherBefore);

// ---- the requests. A week is given by any day of it, and is that of today without one.

[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record GetClassScheduleQuery(Guid BranchId, DateOnly? Week) : IQuery<ClassScheduleWeek>, IBranchScoped;

/// <summary>For the one or the other: a session that stands in the week, or the next session of each service of a student.</summary>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record GetClassScheduleDaysQuery(Guid BranchId, DateOnly? Week, Guid? SessionId, Guid? StudentId)
    : IQuery<IReadOnlyList<ClassScheduleChoice>>, IBranchScoped;

/// <summary>As many of each service as are left for the week, by grade and by student.</summary>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record GetSessionsToPlaceQuery(Guid BranchId, DateOnly? Week) : IQuery<IReadOnlyList<ClassScheduleToPlace>>, IBranchScoped;

/// <param name="Month">As <c>2030-01</c>.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record GetClassScheduleMonthQuery(Guid BranchId, string Month) : IQuery<ClassScheduleMonth>, IBranchScoped;

/// <summary>The newest first.</summary>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record ListClassScheduleChangesQuery(Guid BranchId, DateOnly? Week, int Page = 1, int PageSize = 20)
    : IQuery<PageResponse<ClassScheduleChangeItem>>, IBranchScoped;

/// <summary>Puts the next session of a service on a day: the one with the lowest number that has neither a day nor a place.</summary>
/// <param name="RoomId">Null for none.</param>
/// <param name="Priority">Null for <c>Normal</c>.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record PlaceNextSessionCommand(Guid BranchId, Guid? SessionServiceId, DateOnly? Day, Guid? RoomId, string? Priority)
    : ICommand<ClassScheduleEdit>, IRequiresActiveBranch;

/// <summary>All of it is sent each time.</summary>
/// <param name="Day">Of the week in which the session stands.</param>
/// <param name="RoomId">Null for none.</param>
/// <param name="ExpectedVersion">That of the item.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record ChangePlaceCommand(Guid BranchId, Guid SessionId, DateOnly? Day, Guid? RoomId, string? Priority, uint? ExpectedVersion)
    : ICommand<ClassScheduleEdit>, IRequiresActiveBranch;

[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record GetGroupChoiceQuery(Guid BranchId, Guid SessionId) : IQuery<ClassScheduleGroupChoice>, IBranchScoped;

/// <summary>Puts a session into a group with another one, and takes it out of the group that it has. It gets the Room of the other one.</summary>
/// <param name="WithSessionId">In a group already, or alone. Then the two make a group.</param>
/// <param name="ExpectedVersion">That of the item that comes.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record JoinGroupCommand(Guid BranchId, Guid SessionId, Guid? WithSessionId, uint? ExpectedVersion)
    : ICommand<ClassScheduleEdit>, IRequiresActiveBranch;

/// <summary>Takes a session out of its group. It keeps its day and its Room.</summary>
/// <param name="ExpectedVersion">That of the item.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record LeaveGroupCommand(Guid BranchId, Guid SessionId, uint? ExpectedVersion) : ICommand<ClassScheduleEdit>, IRequiresActiveBranch;

/// <param name="ExpectedVersion">That of the item.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record RemovePlaceCommand(Guid BranchId, Guid SessionId, uint? ExpectedVersion) : ICommand<ClassScheduleEdit>, IRequiresActiveBranch;

/// <param name="SessionIds">Every session on the teacher's day, in the new order.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record SetDayOrderCommand(Guid BranchId, Guid? TeacherId, DateOnly? Day, IReadOnlyList<Guid>? SessionIds)
    : ICommand<ClassScheduleEdit>, IRequiresActiveBranch;

/// <summary>Plans an empty week as the one before it was, as a draft, with the next sessions of each service.</summary>
/// <param name="Week">The one that is planned.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record CopyPreviousWeekCommand(Guid BranchId, DateOnly? Week) : ICommand<ClassSchedulePlanned>, IRequiresActiveBranch;

/// <summary>Plans an empty week by the suggested days, as a draft, when the week before has nothing for it.</summary>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record FillClassScheduleCommand(Guid BranchId, DateOnly? Week) : ICommand<ClassSchedulePlanned>, IRequiresActiveBranch;

/// <param name="ExpectedVersion">That of the Class Schedule. Left out only when the week has none.</param>
[RequiresPermission(IepPermissions.ClassSchedulesManage)]
public sealed record ApproveClassScheduleCommand(Guid BranchId, DateOnly? Week, uint? ExpectedVersion) : ICommand<ClassScheduleWeek>, IRequiresActiveBranch;
