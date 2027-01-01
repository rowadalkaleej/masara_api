using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using FluentValidation;
using Iep.Application.Features.Schedules;
using Iep.Contracts.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Rooms;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>The students with whom the caller holds sessions, at least one.</summary>
/// <param name="Ieps">The Active one of each, by student.</param>
internal sealed record MyStudents(IReadOnlyList<StudentIepRights> Students, IReadOnlyDictionary<Guid, IndividualPlan> Ieps);

/// <summary>The group of a session, when another session is in it too.</summary>
/// <param name="Planned">How many of its sessions are Planned, those that the caller does not see any more included.</param>
internal sealed record MyGroup(Guid Id, int Planned);

/// <summary>A session of the caller, with what it is shown with.</summary>
/// <param name="Room">Null for none.</param>
/// <param name="Group">Null for none.</param>
internal sealed record MySession(Session Session, ServiceView View, IepSession Item, ClassScheduleRoom? Room, MyGroup? Group)
{
    public IepStudent Student => IepReads.StudentOf(View.Rights.Student!);

    public Guid IepId => View.On.Iep.Id;

    /// <summary>In the branch of the student.</summary>
    public DateOnly Today => View.Clock.Today;

    public SessionUse Use => SessionUse.Of(Session, View.Rights.Student!.Id);
}

/// <summary>What the day and the week of the caller share. They go by what is on the sessions themselves, so nothing in them comes from a draft Class
/// Schedule.</summary>
internal sealed class MyDayReads(
    IepDbContext db, SessionStudentReads whose, SessionReads sessions, BranchDateReads dates, IScopeContext scope, ICurrentUser user, TimeProvider clock)
{
    private IQueryable<Session> Mine => db.Sessions.AsNoTracking().Where(Session.HeldBy(user.UserId ?? Guid.Empty));

    /// <summary>Null when there is none.</summary>
    public async Task<MyStudents?> StudentsAsync(CancellationToken ct)
    {
        (IReadOnlyList<StudentIepRights> students, IReadOnlyDictionary<Guid, IndividualPlan> ieps) = await whose.OfAsync(Mine, ct);
        return students.Count == 0 ? null : new MyStudents(students, ieps);
    }

    /// <summary>The branch that the caller works in, with the date it is there. Without one in the request it is that of a student of theirs.</summary>
    public async Task<(Guid Id, DateOnly Today)> BranchAsync(MyStudents of, CancellationToken ct)
    {
        Guid branch = scope.ActiveBranchId ?? of.Students.Min(r => r.Student!.BranchId);
        return (branch, await dates.TodayInAsync(branch, ct));
    }

    /// <summary>Those among these that the caller holds with these students.</summary>
    public async Task<IReadOnlyList<MySession>> SessionsAsync(MyStudents of, IQueryable<Guid> among, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, ServiceView> services = await whose.ViewsAsync(
            of.Students, of.Ieps, await dates.ClocksOfAsync(of.Students.Select(r => r.Student!), clock.GetUtcNow(), ct), ct);
        Guid[] serviceIds = [.. services.Keys];
        List<Session> found = await Mine.Where(s => serviceIds.Contains(s.SessionServiceId) && among.Contains(s.Id)).ToListAsync(ct);
        IReadOnlyList<IepSession> items = await sessions.ItemsAsync(found, services, ct);
        Guid[] roomIds = [.. found.Select(s => s.RoomId).OfType<Guid>().Distinct()];
        Dictionary<Guid, Room> rooms = await db.Rooms.AsNoTracking().Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        foreach (Session planned in found.Where(s => s is { IsPlanned: true, RoomId: not null }))
        {
            if (rooms[planned.RoomId!.Value].BranchId != services[planned.SessionServiceId].Rights.Student!.BranchId)
            {
                planned.LeaveRoom();
            }
        }

        Guid[] groupIds = [.. found.Select(s => s.GroupId).OfType<Guid>().Distinct()];
        Dictionary<Guid, MyGroup> groups = await db.Sessions.Where(s => s.GroupId != null && groupIds.Contains(s.GroupId.Value))
            .GroupBy(s => s.GroupId!.Value).Where(g => g.Count() > 1)
            .Select(g => new { g.Key, Planned = g.Count(s => s.Status == SessionStatus.Planned) })
            .ToDictionaryAsync(g => g.Key, g => new MyGroup(g.Key, g.Planned), ct);
        return
        [
            .. found.Zip(items, (s, item) => new MySession(
                s, services[s.SessionServiceId], item, s.RoomId is { } room ? new ClassScheduleRoom(room, rooms[room].Name, rooms[room].IsActive) : null,
                s.GroupId is { } group ? groups.GetValueOrDefault(group) : null)),
        ];
    }

    /// <summary>Those of one day, by the rule of <see cref="DayList"/>.</summary>
    public static IEnumerable<MySession> InOrder(IEnumerable<MySession> day)
    {
        var byId = day.ToDictionary(m => m.Session.Id);
        return DayList.InOrder(byId.Values.Select(m => new DayEntry(m.Session.Id, m.Session.Priority, m.Session.DayOrder, !m.Session.IsPlanned)))
            .Select(e => byId[e.SessionId]);
    }
}

internal sealed class GetMyTodayHandler(IepDbContext db, MyDayReads days, RunningSessionChecks running, TimeProvider clock) : IQueryHandler<GetMyTodayQuery, MyToday>
{
    public async Task<Result<MyToday>> HandleAsync(GetMyTodayQuery query, CancellationToken ct = default)
    {
        if (await days.StudentsAsync(ct) is not { } students)
        {
            return new MyToday(null, 0, [], [], [], []);
        }

        // Which day it is depends on the branch of the student, so the query takes what can be of today anywhere.
        DateTimeOffset now = clock.GetUtcNow();
        (DateOnly first, DateOnly last, DateTimeOffset since) = (BranchDateReads.EarliestDate(now), BranchDateReads.LatestDate(now), now.AddDays(-2));
        IReadOnlyList<MySession> mine = await days.SessionsAsync(
            students,
            db.Sessions.Where(s => s.RunningSince != null
                || s.Status == SessionStatus.Planned && s.PlannedDate <= last
                || s.Status == SessionStatus.Complete && s.HeldDate >= first && s.HeldDate <= last
                || s.Status == SessionStatus.NotHeld && (s.PlannedDate >= first && s.PlannedDate <= last || s.NotHeldAt >= since)).Select(s => s.Id), ct);
        MySession[] planned = [.. mine.Where(m => m.Session.IsPlanned && m.Session.PlannedDate <= m.Today)];
        IReadOnlyList<SessionUse> runs = await running.RunningWithAsync([.. planned.Select(m => m.Use)], now, ct);
        TodayRow[] left =
        [
            .. planned.GroupBy(m => (IsEarlier: m.Session.NeedsRecording(m.Today), m.Session.PlannedDate))
                .OrderBy(g => g.Key.IsEarlier).ThenBy(g => g.Key.PlannedDate).SelectMany(MyDayReads.InOrder)
                .Select(m => (Of: m, Busy: m.Use.BusyWith(runs).Select(b => b.Part).ToArray()))

                // A group stands where its first session does.
                .GroupBy(m => m.Of.Group?.Id ?? m.Of.Session.Id)

                // When only the caller is busy it stays where it is: that is so for each of them.
                .OrderBy(row => row.Any(m => Array.Exists(m.Busy, p => p != BusyPart.Teacher))).Select(row => RowOf([.. row])),
        ];
        MySession[] open = [.. mine.Where(m => m.Session.RunningSince is not null).OrderBy(m => m.Session.RunningSince)];
        return new MyToday(
            (await days.BranchAsync(students, ct)).Today, left.Length, left,
            [.. open.Where(m => m.Session.IsRunning(now)).Select(m => OpenOf(m, now))],
            [.. open.Where(m => m.Session.IsLeftOpenTooLong(now)).Select(m => OpenOf(m, now))],
            [
                .. mine.Where(IsDoneToday).GroupBy(m => m.Session.PlannedDate).OrderByDescending(g => g.Key ?? DateOnly.MinValue)
                    .SelectMany(MyDayReads.InOrder).Select(m => ItemOf(m, [])),
            ]);
    }

    /// <summary>One that is Complete by its held date, and one that was Not held by its planned date or by the day on which somebody said so.</summary>
    private static bool IsDoneToday(MySession m) => m.Session.Status switch
    {
        SessionStatus.Complete => m.Session.HeldDate == m.Today,
        SessionStatus.NotHeld => m.Session.PlannedDate == m.Today || m.View.Clock.DateOf(m.Session.NotHeldAt) == m.Today,
        _ => false,
    };

    /// <param name="sessions">One, or those of a group.</param>
    private static TodayRow RowOf((MySession Of, BusyPart[] Busy)[] sessions)
    {
        MySession first = sessions[0].Of;
        TodaySession[] items = [.. sessions.Select(m => ItemOf(m.Of, m.Busy))];
        bool areAllHere = first.Group is null || first.Group.Planned == sessions.Length;
        return new TodayRow(
            first.Group?.Id, first.Room, first.Session.DayOrder, areAllHere && Array.TrueForAll(items, i => i.Session.CanStart),
            [
                .. sessions.SelectMany(m => m.Busy).Distinct().Order().Select(p => IepErrors.SessionBusy(p).Code),
                .. areAllHere ? Array.Empty<string>() : [IepErrors.SessionNotYours.Code],
            ],
            items);
    }

    private static TodaySession ItemOf(MySession m, BusyPart[] busy) => new(
        m.Student, m.IepId, m.Item with { CanStart = m.Item.CanStart && busy.Length == 0 }, m.Room, m.Session.DayOrder,
        [.. busy.Select(p => IepErrors.SessionBusy(p).Code)]);

    private static TodayOpenSession OpenOf(MySession m, DateTimeOffset now) =>
        new(m.Student, m.IepId, m.Item, m.Session.RunningSince, m.Session.IsLeftOpenTooLong(now), m.Group?.Id);
}

internal sealed class GetMyWeekValidator : AbstractValidator<GetMyWeekQuery>
{
    public GetMyWeekValidator() => RuleFor(q => q.Week).IsInTheCalendar();
}

internal sealed class GetMyWeekHandler(IepDbContext db, MyDayReads days, BranchWeekReads weeks) : IQueryHandler<GetMyWeekQuery, MyWeek>
{
    public async Task<Result<MyWeek>> HandleAsync(GetMyWeekQuery query, CancellationToken ct = default)
    {
        if (await days.StudentsAsync(ct) is not { } students)
        {
            return new MyWeek(null, null, null, []);
        }

        (Guid branchId, DateOnly today) = await days.BranchAsync(students, ct);
        BranchWeek week = await weeks.OfAsync(branchId, query.Week ?? today, ct);

        // As in the Class Schedule, one that never had a planned date stands on its held date.
        ILookup<DateOnly, MySession> byDay = (await days.SessionsAsync(students, ScheduledSessionReads.IdsIn(db, week.From, week.Last), ct))
            .ToLookup(m => (m.Session.PlannedDate ?? m.Session.HeldDate)!.Value);
        return new MyWeek(
            today, week.First, week.Last,
            [
                .. week.Days.Where(d => d.Date >= week.First || byDay.Contains(d.Date)).Select(d => new MyWeekDay(
                    d.Date, d.IsSchoolDay, d.DayOffNameAr, d.DayOffNameEn,
                    [.. MyDayReads.InOrder(byDay[d.Date]).Select((m, at) => new MyWeekSession(
                        m.Student, m.IepId, m.Item, m.Room, at + 1, m.Group?.Id))])),
            ]);
    }
}
