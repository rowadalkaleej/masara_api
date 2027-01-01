using Education.Contracts;
using Iep.Contracts;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using SharedKernel;

namespace Iep.Application.Features.Schedules;

/// <summary>What a session takes of the day of who holds it, of its student and of its Room.</summary>
/// <param name="Minutes">As it is planned, also when it took longer.</param>
/// <param name="GroupId">Null for none.</param>
internal sealed record DayMinutes(Guid SessionId, DateOnly Day, Guid TeacherId, Guid StudentId, Guid? RoomId, int Minutes, Guid? GroupId = null)
{
    /// <summary>What these take together of the day of a teacher or of a Room. A group is run at once, so it counts once, with its longest session.</summary>
    public static int Of(IEnumerable<DayMinutes> sessions) =>
        sessions.GroupBy(s => s.GroupId ?? s.SessionId).Sum(together => together.Max(s => s.Minutes));
}

/// <summary>A session for which a day is sought.</summary>
/// <param name="TeacherId">Who would hold it then.</param>
/// <param name="LastDay">The last one that it can have; null for no limit.</param>
internal sealed record SessionToPlan(Guid SessionId, Guid TeacherId, Guid StudentId, int Minutes, DateOnly? LastDay)
{
    /// <summary>The other sessions of the group that it would be in there, which stand on that day. They go to its Room with it.</summary>
    public IReadOnlyCollection<Guid> Together { get; init; } = [];
}

/// <summary>The one rule for which day and Room a session can have, on days that were read before (<see cref="PlanningChecks"/>). It asks no database.</summary>
internal sealed class PlanningDays
{
    private readonly DateOnly today;
    private readonly Dictionary<DateOnly, BranchCalendarDay> calendar;
    private readonly ILookup<Guid, TeacherAbsenceSummary> absences;
    private readonly Dictionary<Guid, string> rooms;
    private readonly Dictionary<Guid, DayMinutes> planned;
    private readonly ILookup<(Guid Id, DateOnly Day), DayMinutes> teachers;
    private readonly ILookup<(Guid Id, DateOnly Day), DayMinutes> students;
    private readonly ILookup<(Guid Id, DateOnly Day), DayMinutes> inRooms;

    /// <param name="today">In the branch.</param>
    /// <param name="days">Every day that is asked about.</param>
    /// <param name="absences">Of every teacher that is asked about, on these days.</param>
    /// <param name="rooms">The active ones of the branch.</param>
    /// <param name="planned">What stands on these days, each session once.</param>
    public PlanningDays(
        DateOnly today, IEnumerable<BranchCalendarDay> days, IEnumerable<TeacherAbsenceSummary> absences, IReadOnlyList<RoomSummary> rooms,
        IReadOnlyCollection<DayMinutes> planned)
    {
        (this.today, Rooms) = (today, rooms);
        calendar = days.ToDictionary(d => d.Date);
        this.absences = absences.ToLookup(a => a.TeacherId);
        this.rooms = rooms.ToDictionary(r => r.Id, r => r.Name);
        this.planned = planned.ToDictionary(p => p.SessionId);
        teachers = planned.ToLookup(p => (p.TeacherId, p.Day));
        students = planned.ToLookup(p => (p.StudentId, p.Day));
        inRooms = planned.Where(p => p.RoomId is not null).ToLookup(p => (p.RoomId!.Value, p.Day));
    }

    /// <summary>The same days as they would be once these stand there, each in place of what it took before.</summary>
    public PlanningDays With(IReadOnlyCollection<DayMinutes> placed) => new(
        today, calendar.Values, absences.SelectMany(a => a), Rooms, [.. planned.Values.ExceptBy(placed.Select(p => p.SessionId), p => p.SessionId), .. placed]);

    /// <summary>Those that can be chosen, as they were given.</summary>
    public IReadOnlyList<RoomSummary> Rooms { get; }

    public bool IsAbsent(Guid teacherId, DateOnly day) => absences[teacherId].Any(a => a.StartDate <= day && a.EndDate >= day);

    /// <summary>Why the session cannot stand there; null when it can.</summary>
    /// <param name="roomId">Null for none.</param>
    public Error? RefusalOf(SessionToPlan session, DateOnly day, Guid? roomId) => RefusalOfDay(session, day) ?? RefusalOfRoom(session, day, roomId);

    /// <summary>The same without a Room.</summary>
    public Error? RefusalOfDay(SessionToPlan session, DateOnly day)
    {
        BranchCalendarDay at = calendar[day];
        return day < today ? IepErrors.SessionDayPast
            : day > session.LastDay ? IepErrors.SessionDayAfterEnd(session.LastDay.Value)
            : !at.IsSchoolDay ? IepErrors.SessionDayNoSchool
            : at is { DayOffNameAr: { } nameAr, DayOffNameEn: { } nameEn } ? IepErrors.SessionDayOff(nameAr, nameEn)
            : RefusalOfHolder(session, day) is { } notThem ? notThem
            : IsOver(session with { Together = [] }, day, students[(session.StudentId, day)]) ? IepErrors.SessionStudentFull
            : null;
    }

    /// <summary>Why this person does not hold the session on this day; null when they can. Nothing is asked about the day itself.</summary>
    public Error? RefusalOfHolder(SessionToPlan session, DateOnly day) =>
        IsAbsent(session.TeacherId, day) ? IepErrors.SessionTeacherAbsent
        : IsOver(session, day, teachers[(session.TeacherId, day)]) ? IepErrors.SessionTeacherFull
        : null;

    /// <summary>With the session, the day of who holds it or of its Room is longer than the school day.</summary>
    /// <param name="roomId">Null for none.</param>
    public bool IsTooLong(SessionToPlan session, DateOnly day, Guid? roomId) =>
        IsOver(session, day, teachers[(session.TeacherId, day)]) || roomId is { } room && IsRoomOver(session, day, room);

    /// <summary>The lightest day on which the session can stand; null when there is none.</summary>
    /// <param name="service">Its own. Outside its dates a Supervisor can place a session, but no day is suggested.</param>
    /// <param name="withService">The days on which the student has the service already.</param>
    /// <param name="roomId">The Room that it takes along; null for none.</param>
    public DateOnly? SuggestedDay(SessionToPlan session, SessionService service, IReadOnlyCollection<DateOnly> withService, Guid? roomId = null) =>
        DaySuggestion.Of(calendar.Keys.Select(day => new DayToSuggest(
            day, service.RunsOn(day) && RefusalOf(session, day, roomId) is null, DayMinutes.Of(teachers[(session.TeacherId, day)]), withService.Contains(day))));

    /// <summary>Why a session that stands somewhere cannot change so. What it keeps is not asked about again, however full or impossible it is by now. On a
    /// day before today it keeps everything, unless it goes to a later one.</summary>
    /// <param name="to">With a day.</param>
    public Error? RefusalOfMove(SessionToPlan session, SessionPlan from, SessionPlan to)
    {
        DateOnly day = to.Day!.Value;
        return to == from ? null
            : to.Day != from.Day ? RefusalOf(session, day, to.RoomId)
            : day < today ? IepErrors.SessionDayPast
            : to.RoomId != from.RoomId ? RefusalOfRoom(session, day, to.RoomId)
            : null;
    }

    /// <summary>Why a session cannot come to a group on the day that it has already; null when it can. The day itself is not asked about again, and one that is
    /// too long already is in the way only when the group makes it longer.</summary>
    /// <param name="session">With those that it comes to.</param>
    /// <param name="from">With a day.</param>
    /// <param name="roomId">That of the group; null for none.</param>
    public Error? RefusalOfJoining(SessionToPlan session, SessionPlan from, Guid? roomId)
    {
        DateOnly day = from.Day!.Value;
        return day < today ? IepErrors.SessionDayPast
            : IsLongerAndOver(teachers[(session.TeacherId, day)]) ? IepErrors.SessionTeacherFull
            : roomId is not { } room ? null
            : room != from.RoomId && !rooms.ContainsKey(room) ? IepErrors.SessionRoomNotOffered(room)
            : IsLongerAndOver(inRooms[(room, day)]) ? IepErrors.SessionRoomFull(room, rooms.GetValueOrDefault(room) ?? string.Empty)
            : null;

        bool IsLongerAndOver(IEnumerable<DayMinutes> standing) =>
            IsOver(session, day, standing) && MinutesWith(session, standing) > DayMinutes.Of(standing);
    }

    /// <summary>The Rooms in which the session would not fit on this day.</summary>
    public IReadOnlyList<Guid> FullRooms(SessionToPlan session, DateOnly day) => [.. rooms.Keys.Where(r => IsRoomOver(session, day, r))];

    private Error? RefusalOfRoom(SessionToPlan session, DateOnly day, Guid? roomId) =>
        roomId is not { } room ? null
        : !rooms.TryGetValue(room, out string? name) ? IepErrors.SessionRoomNotOffered(room)
        : IsRoomOver(session, day, room) ? IepErrors.SessionRoomFull(room, name)
        : null;

    private bool IsRoomOver(SessionToPlan session, DateOnly day, Guid roomId) => IsOver(session, day, inRooms[(roomId, day)]);

    /// <summary>With the session the day would be longer than the school day. Exactly as long fits, and without a length everything does.</summary>
    /// <param name="standing">What stands on the day of the teacher, the student or the Room that it is about.</param>
    private bool IsOver(SessionToPlan session, DateOnly day, IEnumerable<DayMinutes> standing) =>
        calendar[day].SchoolDayMinutes is { } length && MinutesWith(session, standing) > length;

    /// <summary>How long the day is with the session and those that are together with it, which can be among those that stand there already.</summary>
    private int MinutesWith(SessionToPlan session, IEnumerable<DayMinutes> standing) =>
        DayMinutes.Of(standing.Where(p => p.SessionId != session.SessionId && !session.Together.Contains(p.SessionId)))
            + session.Together.Select(id => planned.GetValueOrDefault(id)?.Minutes ?? 0).Append(session.Minutes).Max();
}
