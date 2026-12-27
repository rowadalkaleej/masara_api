using Education.Contracts;
using Iep.Contracts;
using Iep.Domain;
using Iep.Domain.Schedules;
using SharedKernel;

namespace Iep.Application.Features.Schedules;

/// <summary>What a session takes of the day of who holds it, of its student and of its Room.</summary>
/// <param name="Minutes">As it is planned, also when it took longer.</param>
internal sealed record DayMinutes(Guid SessionId, DateOnly Day, Guid TeacherId, Guid StudentId, Guid? RoomId, int Minutes);

/// <summary>A session for which a day is sought.</summary>
/// <param name="TeacherId">Who would hold it then.</param>
/// <param name="LastDay">The last one that it can have; null for no limit.</param>
internal sealed record SessionToPlan(Guid SessionId, Guid TeacherId, Guid StudentId, int Minutes, DateOnly? LastDay);

/// <summary>The one rule for which day and Room a session can have, on days that were read before (<see cref="PlanningChecks"/>). It asks no database.</summary>
internal sealed class PlanningDays
{
    private readonly DateOnly today;
    private readonly Dictionary<DateOnly, BranchCalendarDay> calendar;
    private readonly ILookup<Guid, TeacherAbsenceSummary> absences;
    private readonly Dictionary<Guid, string> rooms;
    private readonly Dictionary<Guid, DayMinutes> planned;
    private readonly Dictionary<(Guid Id, DateOnly Day), int> teachers;
    private readonly Dictionary<(Guid Id, DateOnly Day), int> students;
    private readonly Dictionary<(Guid Id, DateOnly Day), int> inRooms;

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
        teachers = SumOf(planned, p => p.TeacherId);
        students = SumOf(planned, p => p.StudentId);
        inRooms = SumOf(planned.Where(p => p.RoomId is not null), p => p.RoomId!.Value);
    }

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
            : at.DayOffName is { } name ? IepErrors.SessionDayOff(name)
            : IsAbsent(session.TeacherId, day) ? IepErrors.SessionTeacherAbsent
            : IsOver(session, day, teachers, session.TeacherId, p => p.TeacherId) ? IepErrors.SessionTeacherFull
            : IsOver(session, day, students, session.StudentId, p => p.StudentId) ? IepErrors.SessionStudentFull
            : null;
    }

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

    /// <summary>The Rooms in which the session would not fit on this day.</summary>
    public IReadOnlyList<Guid> FullRooms(SessionToPlan session, DateOnly day) => [.. rooms.Keys.Where(r => IsRoomOver(session, day, r))];

    private Error? RefusalOfRoom(SessionToPlan session, DateOnly day, Guid? roomId) =>
        roomId is not { } room ? null
        : !rooms.TryGetValue(room, out string? name) ? IepErrors.SessionRoomNotOffered(room)
        : IsRoomOver(session, day, room) ? IepErrors.SessionRoomFull(room, name)
        : null;

    private bool IsRoomOver(SessionToPlan session, DateOnly day, Guid roomId) => IsOver(session, day, inRooms, roomId, p => p.RoomId);

    /// <summary>With the session the day would be longer than the school day. Exactly as long fits, and without a length everything does.</summary>
    /// <param name="of">Which of the three it is about.</param>
    private bool IsOver(SessionToPlan session, DateOnly day, Dictionary<(Guid Id, DateOnly Day), int> sums, Guid id, Func<DayMinutes, Guid?> of)
    {
        if (calendar[day].SchoolDayMinutes is not { } length)
        {
            return false;
        }

        // It can be among them already.
        int own = planned.GetValueOrDefault(session.SessionId) is { } p && p.Day == day && of(p) == id ? p.Minutes : 0;
        return sums.GetValueOrDefault((id, day)) - own + session.Minutes > length;
    }

    private static Dictionary<(Guid Id, DateOnly Day), int> SumOf(IEnumerable<DayMinutes> planned, Func<DayMinutes, Guid> of) =>
        planned.GroupBy(p => (of(p), p.Day)).ToDictionary(g => g.Key, g => g.Sum(p => p.Minutes));
}
