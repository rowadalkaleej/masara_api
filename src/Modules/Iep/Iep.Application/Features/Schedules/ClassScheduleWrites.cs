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

/// <summary>The one way of every change of the plan of a session, from the Class Schedule or from the IEP: its line in the history of the IEP, and what it means
/// for the weeks that it leaves and enters. Whoever calls it took the lock of the branch and that of the student, and saves.</summary>
internal sealed class ClassScheduleWrites(
    IepDbContext db, BranchWeekReads weeks, PlannedWeekReads schedules, IepReads ieps, ICurrentUser user, TimeProvider clock)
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
        (Session session, SessionService service, Guid studentId, Guid branchId) = of;
        (SessionPlan before, Guid heldBy) = (session.Plan, session.HolderId);
        session.PlanFor(plan, order, service);
        if (plan.Day != before.Day)
        {
            LogDays(service.IepId, [DayChangeOf(session, service, before.Day, await ieps.NameAsync(service.ProviderId, ct))]);
        }

        await DropPlaceAsync(session.Id, ct);
        (BranchWeek? left, BranchWeek? entered) = (await WeekOfAsync(branchId, before.Day, ct), await WeekOfAsync(branchId, plan.Day, ct));
        bool isOne = left?.First == entered?.First;
        Dictionary<Guid, string> rooms = await NamesOfRoomsAsync([before.RoomId, plan.RoomId], ct);
        foreach (BranchWeek week in new[] { left, isOne ? null : entered }.OfType<BranchWeek>())
        {
            if (await schedules.ScheduleOfAsync(week, ct) is not { } schedule)
            {
                continue;
            }

            Touch(schedule);
            if (schedule.IsApproved)
            {
                db.ClassScheduleChanges.Add(ClassScheduleChange.OfSession(
                    schedule,
                    isOne ? ClassScheduleChangeKind.Changed : week == left ? ClassScheduleChangeKind.Removed : ClassScheduleChangeKind.Placed,
                    new ChangedSession(session.Id, studentId, service.ServiceNameAr, service.ServiceNameEn, session.Number), session.HolderId,
                    LoggedOf(before), LoggedOf(plan), UserId, clock.GetUtcNow()));
                TellChanged(schedule, [heldBy, session.HolderId]);
            }
        }

        LoggedPlan LoggedOf(SessionPlan p) => new(p.Day, p.RoomId is { } room ? rooms[room] : null, p.Priority);
    }

    /// <summary>The order of a teacher's day changed in an approved week.</summary>
    public void LogOrder(ClassSchedule schedule, Guid teacherId, DateOnly day)
    {
        db.ClassScheduleChanges.Add(ClassScheduleChange.OfOrder(schedule, teacherId, day, UserId, clock.GetUtcNow()));
        TellChanged(schedule, [teacherId]);
    }

    /// <summary>The draft that a place needs: the one of the week, or a new one.</summary>
    public void DraftIn(PlannedWeek week)
    {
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
