using BuildingBlocks;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Schedules;

/// <summary>A session that gets another plan.</summary>
/// <param name="Session">The one that is saved.</param>
/// <param name="Service">Only to read.</param>
/// <param name="BranchId">Where the student is now.</param>
internal sealed record SessionToSchedule(Session Session, SessionService Service, Guid StudentId, Guid BranchId);

/// <summary>A change of one session, for the log of its week.</summary>
/// <param name="HeldBefore">Who held it before.</param>
internal sealed record PlanChange(ClassScheduleChangeKind Kind, SessionToSchedule Of, SessionPlan Before, Guid HeldBefore);

/// <summary>The one way of every change of the plan of a session, from the Class Schedule or from the IEP: its line in the history of the IEP, and what it means
/// for the weeks that it leaves and enters. Whoever calls it took the lock of the branch and that of the student, and saves.</summary>
internal sealed class ClassScheduleWrites(
    IepDbContext db, BranchWeekReads weeks, PlannedWeekReads schedules, SessionGroupWrites groups, IepReads ieps, ICurrentUser user, TimeProvider clock)
{
    public Guid UserId => user.UserId ?? Guid.Empty;

    /// <summary>Taken before that of any student.</summary>
    public Task LockAsync(Guid branchId, CancellationToken ct) => db.Database.LockAsync(IepLocks.ClassSchedule, branchId, ct);

    /// <summary>After it, those of the students of these sessions.</summary>
    public async Task LockStudentsAsync(IReadOnlyCollection<Guid> sessionIds, CancellationToken ct) =>
        await db.Database.LockManyAsync(
            IepLocks.Student,
            await (
                from s in db.Sessions
                join v in db.SessionServices on s.SessionServiceId equals v.Id
                join i in db.Ieps on v.IepId equals i.Id
                where sessionIds.Contains(s.Id)
                select i.StudentId).Distinct().ToListAsync(ct), ct);

    /// <summary>Puts the plan on the session itself, so that it is in force. An approved week that the session leaves or enters logs it, and its teachers are
    /// told.</summary>
    /// <param name="plan">Another one than it has.</param>
    /// <param name="order">Of the day; null without one.</param>
    public async Task PlanAsync(SessionToSchedule of, SessionPlan plan, int? order, CancellationToken ct)
    {
        (Session session, SessionService service, _, Guid branchId) = of;
        (SessionPlan before, Guid heldBy) = (session.Plan, session.HolderId);
        session.PlanFor(plan, order, service);
        if (plan.Day != before.Day)
        {
            LogDays(service.IepId, [DayChangeOf(session, service, before.Day, await ieps.NameAsync(service.ProviderId, ct))]);
        }

        await DropPlaceAsync(session.Id, ct);
        IReadOnlyList<PlanChange> alone = await LeftAloneAsync(branchId, ct);
        (BranchWeek? left, BranchWeek? entered) = (await WeekOfAsync(branchId, before.Day, ct), await WeekOfAsync(branchId, plan.Day, ct));
        bool isOne = left?.First == entered?.First;
        foreach (BranchWeek week in new[] { left, isOne ? null : entered }.OfType<BranchWeek>())
        {
            PlanChange change = new(
                isOne ? ClassScheduleChangeKind.Changed : week == left ? ClassScheduleChangeKind.Removed : ClassScheduleChangeKind.Placed, of, before, heldBy);
            await LogAsync(week, week == left ? [change, .. alone] : [change], ct);
        }
    }

    /// <summary>These are in the group from now on, on the day that they have and in its Room. All of them are in force.</summary>
    /// <param name="roomId">Null for none.</param>
    public async Task GroupAsync(IReadOnlyList<SessionToSchedule> joining, Guid groupId, Guid? roomId, CancellationToken ct)
    {
        List<PlanChange> changes = [];
        foreach (SessionToSchedule of in joining)
        {
            changes.Add(new PlanChange(ClassScheduleChangeKind.Grouped, of, of.Session.Plan, of.Session.HolderId));
            of.Session.PlanFor(of.Session.Plan with { RoomId = roomId }, of.Session.DayOrder, of.Service);
            of.Session.JoinGroup(groupId);
        }

        await LogGroupingAsync(changes, ct);
    }

    /// <summary>It is in its group no longer, and keeps its day and its Room. It is in force.</summary>
    public async Task UngroupAsync(SessionToSchedule of, CancellationToken ct)
    {
        of.Session.LeaveGroup();
        await LogGroupingAsync([new PlanChange(ClassScheduleChangeKind.Ungrouped, of, of.Session.Plan, of.Session.HolderId)], ct);
    }

    /// <summary>The order of a teacher's day changed in an approved week.</summary>
    public void LogOrder(ClassSchedule schedule, Guid teacherId, DateOnly day)
    {
        db.ClassScheduleChanges.Add(ClassScheduleChange.OfOrder(schedule, teacherId, day, UserId, clock.GetUtcNow()));
        TellChanged(schedule, [teacherId]);
    }

    /// <summary>After every change of the places of a draft, and before it is saved: the last one of a group is in none any more, and the week has the draft that a
    /// place needs, its own or a new one.</summary>
    public async Task FollowDraftAsync(PlannedWeek week, CancellationToken ct)
    {
        await groups.FollowAsync(ct);
        if (week.Schedule is { } schedule)
        {
            Touch(schedule);
        }
        else
        {
            db.ClassSchedules.Add(ClassSchedule.Of(week.Week.BranchId, week.Week.First, UserId, clock.GetUtcNow()));
        }
    }

    /// <summary>It gets another version, also when the clock did not move.</summary>
    public void Touch(ClassSchedule schedule)
    {
        schedule.Touch(clock.GetUtcNow());
        db.Entry(schedule).Property(s => s.ChangedAt).IsModified = true;
    }

    /// <summary>One line in the history of an IEP, for all of its sessions that got another day at once.</summary>
    public void LogDays(Guid iepId, IReadOnlyList<IepChange> changes) =>
        db.History.Add(IepHistoryEntry.Of(iepId, IepHistoryKind.PlannedDateChanged, changes, UserId, clock.GetUtcNow()));

    /// <summary>For <see cref="LogDays"/>.</summary>
    /// <param name="session">With the day that it has now.</param>
    /// <param name="provider">The name of who gives the service.</param>
    public static IepChange DayChangeOf(Session session, SessionService service, DateOnly? before, IepValue provider) =>
        new("plannedDate", IepValue.Of(before), IepValue.Of(session.PlannedDate), session.Named(service, provider));

    private async Task LogGroupingAsync(List<PlanChange> changes, CancellationToken ct)
    {
        (Session session, _, _, Guid branchId) = changes[0].Of;
        await LogAsync((await WeekOfAsync(branchId, session.PlannedDate, ct))!, [.. changes, .. await LeftAloneAsync(branchId, ct)], ct);
    }

    /// <summary>The last ones of a group that others left with this change. That they are in none any more is a change of them too, on the same day.</summary>
    private async Task<IReadOnlyList<PlanChange>> LeftAloneAsync(Guid branchId, CancellationToken ct)
    {
        List<PlanChange> alone = [];
        foreach (Session last in await groups.FollowAsync(ct))
        {
            SessionService service = await db.SessionServices.AsNoTracking().SingleAsync(s => s.Id == last.SessionServiceId, ct);
            Guid studentId = await db.Ieps.Where(i => i.Id == service.IepId).Select(i => i.StudentId).SingleAsync(ct);
            alone.Add(new PlanChange(
                ClassScheduleChangeKind.Ungrouped, new SessionToSchedule(last, service, studentId, branchId), last.Plan, last.HolderId));
        }

        return alone;
    }

    /// <summary>The Class Schedule of the week has changed. An approved one logs each of these, and its teachers are told once.</summary>
    /// <param name="changes">With the sessions as they are now.</param>
    private async Task LogAsync(BranchWeek week, IReadOnlyList<PlanChange> changes, CancellationToken ct)
    {
        if (await schedules.ScheduleOfAsync(week, ct) is not { } schedule)
        {
            return;
        }

        Touch(schedule);
        if (!schedule.IsApproved)
        {
            return;
        }

        Dictionary<Guid, string> rooms = await NamesOfRoomsAsync(changes.SelectMany(c => new[] { c.Before.RoomId, c.Of.Session.RoomId }), ct);
        foreach (PlanChange change in changes)
        {
            (Session session, SessionService service, Guid studentId, _) = change.Of;
            db.ClassScheduleChanges.Add(ClassScheduleChange.OfSession(
                schedule, change.Kind, new ChangedSession(session.Id, studentId, service.ServiceNameAr, service.ServiceNameEn, session.Number), session.HolderId,
                LoggedOf(change.Before), LoggedOf(session.Plan), UserId, clock.GetUtcNow()));
        }

        TellChanged(schedule, changes.SelectMany(c => new[] { c.HeldBefore, c.Of.Session.HolderId }));

        LoggedPlan LoggedOf(SessionPlan p) => new(p.Day, p.RoomId is { } room ? rooms[room] : null, p.Priority);
    }

    /// <summary>A session that is in force has no place in a draft.</summary>
    private async Task DropPlaceAsync(Guid sessionId, CancellationToken ct)
    {
        if (await db.SchedulePlaces.SingleOrDefaultAsync(p => p.SessionId == sessionId, ct) is not { } place)
        {
            return;
        }

        db.SchedulePlaces.Remove(place);
        if (await schedules.ScheduleOfAsync(await weeks.OfAsync(place.BranchId, place.Day, ct), ct) is { } schedule)
        {
            Touch(schedule);
        }
    }

    private async Task<BranchWeek?> WeekOfAsync(Guid branchId, DateOnly? day, CancellationToken ct) =>
        day is { } known ? await weeks.OfAsync(branchId, known, ct) : null;

    private async Task<Dictionary<Guid, string>> NamesOfRoomsAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        Guid[] known = [.. ids.OfType<Guid>().Distinct()];
        return known.Length == 0 ? [] : await db.Rooms.Where(r => known.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
    }

    private void TellChanged(ClassSchedule schedule, IEnumerable<Guid> teacherIds)
    {
        DateTimeOffset now = clock.GetUtcNow();
        db.Outbox().Enqueue(new ClassScheduleChanged(Guid.CreateVersion7(), now, schedule.BranchId, schedule.FirstDay, [.. teacherIds.Distinct()], UserId));
    }
}
