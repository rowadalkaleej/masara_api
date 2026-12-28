using Iep.Application.Features.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>A session service of an Active IEP in the branch.</summary>
/// <param name="Next">The session that would be placed next: the first Planned one without a day and without a place that counts. Null when there is none.
/// </param>
/// <param name="Open">How many such sessions there are.</param>
internal sealed record ServiceToPlan(SessionService Service, ScheduledIep Iep, Session? Next, int Open);

/// <summary>A week of a branch with everything that is decided on in it.</summary>
/// <param name="Schedule">Null while there is none.</param>
/// <param name="InBranch">Every student who is in the branch now.</param>
/// <param name="Services">By id.</param>
/// <param name="Planning">For every teacher of the sessions and the services.</param>
internal sealed record PlannedWeek(
    BranchWeek Week, DateOnly Today, ClassSchedule? Schedule, IReadOnlySet<Guid> InBranch, IReadOnlyList<ScheduledSession> Sessions,
    IReadOnlyDictionary<Guid, ServiceToPlan> Services, PlanningDays Planning)
{
    public bool IsOver => Week.IsOver(Today);

    /// <summary>The version of the Class Schedule when the week was read; null while there is none. Saving a change gives <see cref="Schedule"/> another one.</summary>
    public uint? Version { get; } = Schedule?.Version;

    public ScheduledSession? Find(Guid sessionId) => Sessions.SingleOrDefault(s => s.Session.Id == sessionId);

    /// <summary>The others of its group.</summary>
    public IReadOnlyList<ScheduledSession> TogetherWith(ScheduledSession session) => [.. session.Together.Select(id => Find(id)!)];

    /// <summary>The list of a teacher's day.</summary>
    public IReadOnlyList<ScheduledSession> DayOf(Guid teacherId, DateOnly day) => [.. Sessions.Where(s => s.Session.HolderId == teacherId && s.Day == day)];

    /// <summary>The number of one that comes to the day of this teacher.</summary>
    public int NextOrder(Guid teacherId, DateOnly day) => DayList.NextOrder(DayOf(teacherId, day).Select(s => s.Entry));

    /// <summary>Why a session does not come to another one and its group; null when it does. It is the one place for it, for what is offered and for what is
    /// asked.</summary>
    public Error? RefusalOfJoining(ScheduledSession joining, ScheduledSession to)
    {
        ScheduledSession[] members = [to, .. TogetherWith(to)];
        return !joining.Service.IsGroup || !to.Service.IsGroup ? IepErrors.GroupServiceNotGroup
            : joining.Session.HolderId != to.Session.HolderId ? IepErrors.GroupAnotherTeacher
            : joining.Day != to.Day ? IepErrors.GroupAnotherDay
            : Array.Exists(members, m => m.Iep.StudentId == joining.Iep.StudentId) ? IepErrors.GroupSameStudent
            : members.Append(joining).Select(m => m.Session.PlanRefusal).FirstOrDefault(r => r is not null) is { } notNow ? notNow
            : joining.IsDraft != to.IsDraft ? IepErrors.GroupApproveFirst
            : Planning.RefusalOfJoining(
                joining.ToPlan(joining.Day) with { Together = [.. members.Select(m => m.Session.Id)] }, joining.Plan, to.Plan.RoomId);
    }

    /// <summary>What a place is refused with now; null when it still holds, and of a session that is in force.</summary>
    public string? ProblemOf(ScheduledSession session) => session.Place is not { } place ? null
        : (session.Session.PlanRefusal ?? Planning.RefusalOf(session.ToPlan(place.Day), place.Day, place.RoomId))?.Code;
}

/// <summary>Reads a week in a fixed number of queries. A command does it after its locks.</summary>
internal sealed class PlannedWeekReads(
    IepDbContext db, IStudentDirectory students, BranchWeekReads weeks, BranchDateReads dates, ScheduledSessionReads scheduled, PlanningChecks checks)
{
    /// <param name="day">Any day of it; null for today.</param>
    public async Task<PlannedWeek> OfAsync(Guid branchId, DateOnly? day, CancellationToken ct)
    {
        DateOnly today = await dates.TodayInAsync(branchId, ct);
        BranchWeek week = await weeks.OfAsync(branchId, day ?? today, ct);
        ClassSchedule? schedule = await ScheduleOfAsync(week, ct);
        IReadOnlySet<Guid> ids = await students.GetIdsInBranchAsync(branchId, ct);
        Guid[] inBranch = [.. ids];
        IReadOnlyList<ScheduledSession> sessions = await scheduled.InAsync(branchId, inBranch, week.From, week.Last, ct);
        IReadOnlyList<ServiceToPlan> services = await ServicesAsync(week, today, inBranch, ct);
        PlanningDays planning = await checks.OfAsync(
            branchId, today, week.Days, sessions,
            sessions.Select(s => s.Session.HolderId).Concat(services.Select(s => s.Service.ProviderId)).Concat(services.Select(s => s.Next?.HolderId).OfType<Guid>()),
            ct);
        return new PlannedWeek(week, today, schedule, ids, sessions, services.ToDictionary(s => s.Service.Id), planning);
    }

    /// <summary>The Class Schedule of a week; null while there is none. When the school days changed since, two can fall in the seven days of one week. Then it
    /// is always the first.</summary>
    public Task<ClassSchedule?> ScheduleOfAsync(BranchWeek week, CancellationToken ct) =>
        db.ClassSchedules.Where(s => s.BranchId == week.BranchId && s.FirstDay >= week.From && s.FirstDay <= week.Last).OrderBy(s => s.FirstDay)
            .FirstOrDefaultAsync(ct);

    /// <summary>The places of a branch that hold their session. One in a week that is over does not: that draft was never approved, and nobody can take it out
    /// of there any more, so its session is free to be placed again.</summary>
    /// <param name="week">Any one of the branch.</param>
    private IQueryable<SchedulePlace> Holding(BranchWeek week, DateOnly today)
    {
        DateOnly from = week.Shape.StartOfBreakBefore(week.Shape.FirstFrom(today));
        return db.SchedulePlaces.Where(p => p.BranchId == week.BranchId && p.Day >= from);
    }

    private async Task<IReadOnlyList<ServiceToPlan>> ServicesAsync(BranchWeek week, DateOnly today, Guid[] inBranch, CancellationToken ct)
    {
        var services = await (
            from v in db.SessionServices
            join i in db.Ieps on v.IepId equals i.Id
            where i.Status == IepStatus.Active && inBranch.Contains(i.StudentId)
            select new { Service = v, i.StudentId, i.Status, i.EndDate, i.GraceDays }).AsNoTracking().ToListAsync(ct);
        Guid[] serviceIds = [.. services.Select(s => s.Service.Id)];
        IQueryable<SchedulePlace> holding = Holding(week, today);
        IQueryable<Session> open = db.Sessions.AsNoTracking().Where(s => serviceIds.Contains(s.SessionServiceId)
            && s.Status == SessionStatus.Planned && s.PlannedDate == null && !holding.Any(p => p.SessionId == s.Id));
        Dictionary<Guid, int> counts = await open.GroupBy(s => s.SessionServiceId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        Dictionary<Guid, Session> next = await (
            from first in open.GroupBy(s => s.SessionServiceId).Select(g => new { SessionServiceId = g.Key, Number = g.Min(s => s.Number) })
            join s in open on first equals new { s.SessionServiceId, s.Number }
            select s).ToDictionaryAsync(s => s.SessionServiceId, ct);
        return
        [
            .. services.Select(s => new ServiceToPlan(
                s.Service, new ScheduledIep(s.Service.IepId, s.StudentId, s.Status, IndividualPlan.LastSessionDayOf(s.EndDate, s.GraceDays)),
                next.GetValueOrDefault(s.Service.Id), counts.GetValueOrDefault(s.Service.Id))),
        ];
    }
}
