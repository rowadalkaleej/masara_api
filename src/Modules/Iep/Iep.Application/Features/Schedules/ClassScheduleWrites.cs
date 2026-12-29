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
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>A session that gets another plan.</summary>
/// <param name="Session">The one that is saved.</param>
/// <param name="Service">Only to read.</param>
/// <param name="BranchId">Where the student is now.</param>
internal sealed record SessionToSchedule(Session Session, SessionService Service, Guid StudentId, Guid BranchId)
{
    public static SessionToSchedule Of(SessionToChange found) =>
        new(found.Session, found.On.Service, found.Rights.Student!.Id, found.Rights.Student.BranchId);
}

/// <summary>A change of one session, for the log of its week.</summary>
/// <param name="HeldBefore">Who held it before.</param>
internal sealed record PlanChange(ClassScheduleChangeKind Kind, SessionToSchedule Of, SessionPlan Before, Guid HeldBefore);

/// <summary>The one way of every change of the plan of a session, from the Class Schedule or from the IEP: its line in the history of the IEP, and what it means
/// for the weeks that it leaves and enters. Whoever calls it took the lock of the branch and that of the student, and saves.</summary>
internal sealed class ClassScheduleWrites(
    IepDbContext db, BranchWeekReads weeks, PlannedWeekReads schedules, SessionGroupWrites groups, IepReads ieps, IStudentDirectory students, BranchDateReads dates,
    ICurrentUser user, TimeProvider clock)
{
    /// <summary>The guardians are told of a change today and on so many days after it. It is no setting.</summary>
    private const int DaysToTellGuardians = 2;

    public Guid UserId => user.UserId ?? Guid.Empty;

    /// <summary>Taken before that of any student.</summary>
    public Task LockAsync(Guid branchId, CancellationToken ct) => db.Database.LockAsync(IepLocks.ClassSchedule, branchId, ct);

    /// <summary>The same for the branch in which the student of this IEP is. They can move until their own lock is taken too, so whoever calls it compares the
    /// branch then.</summary>
    /// <param name="iepId">The empty id when there is none.</param>
    /// <returns>Null when there is no such IEP. Then no lock is taken.</returns>
    public async Task<Guid?> LockBranchOfAsync(Guid iepId, CancellationToken ct)
    {
        Guid studentId = await db.Ieps.Where(i => i.Id == iepId).Select(i => i.StudentId).SingleOrDefaultAsync(ct);
        Guid? branchId = (await students.GetAsync([studentId], ct)).SingleOrDefault()?.BranchId;
        if (branchId is { } known)
        {
            await LockAsync(known, ct);
        }

        return branchId;
    }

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
    /// <param name="holderId">Who holds it from then on; null for who does it by itself. Only with another day.</param>
    public async Task PlanAsync(SessionToSchedule of, SessionPlan plan, int? order, CancellationToken ct, Guid? holderId = null)
    {
        (Session session, SessionService service, _, Guid branchId) = of;
        (SessionPlan before, Guid heldBy) = (session.Plan, session.HolderId);
        DateOnly today = await dates.TodayInAsync(branchId, ct);
        session.PlanFor(plan, order, service, today);
        if (holderId is { } holder)
        {
            session.SetSubstitute(holder == session.ProviderId ? null : holder, today);
        }

        if (plan.Day != before.Day)
        {
            LogDays(service.IepId, [DayChangeOf(session, service, before.Day, await ieps.NameAsync(service.ProviderId, ct))]);
        }

        await DropPlaceAsync(session.Id, ct);
        IReadOnlyList<PlanChange> alone = await LeftAloneAsync(branchId, ct);
        (BranchWeek? left, BranchWeek? entered) = (await WeekOfAsync(branchId, before.Day, ct), await WeekOfAsync(branchId, plan.Day, ct));
        bool isOne = left?.First == entered?.First;

        // The days on which the guardians could read it before, and can now: only those of an approved week.
        (DateOnly? shownBefore, DateOnly? shown) = (null, null);
        foreach (BranchWeek week in new[] { left, isOne ? null : entered }.OfType<BranchWeek>())
        {
            PlanChange change = new(
                isOne ? ClassScheduleChangeKind.Changed : week == left ? ClassScheduleChangeKind.Removed : ClassScheduleChangeKind.Placed, of, before, heldBy);
            if (await LogAsync(week, week == left ? [change, .. alone] : [change], ct))
            {
                (shownBefore, shown) = (week == left ? before.Day : shownBefore, week == entered || isOne ? plan.Day : shown);
            }
        }

        if (ChangesWhatIsRead(before, heldBy, session) && (IsClose(shownBefore, today) || IsClose(shown, today)))
        {
            TellGuardians([of], shown is null ? shownBefore!.Value : entered!.First, isGone: shown is null);
        }
    }

    /// <summary>These are in the group from now on, on the day that they have and in its Room. All of them are in force.</summary>
    /// <param name="roomId">Null for none.</param>
    public async Task GroupAsync(IReadOnlyList<SessionToSchedule> joining, Guid groupId, Guid? roomId, CancellationToken ct)
    {
        List<PlanChange> changes = [];
        DateOnly today = await dates.TodayInAsync(joining[0].BranchId, ct);
        foreach (SessionToSchedule of in joining)
        {
            changes.Add(new PlanChange(ClassScheduleChangeKind.Grouped, of, of.Session.Plan, of.Session.HolderId));
            of.Session.PlanFor(of.Session.Plan with { RoomId = roomId }, of.Session.DayOrder, of.Service, today);
            of.Session.JoinGroup(groupId, today);
        }

        await LogGroupingAsync(changes, ct);
    }

    /// <summary>It is in its group no longer, and keeps its day and its Room. It is in force.</summary>
    public async Task UngroupAsync(SessionToSchedule of, CancellationToken ct)
    {
        of.Session.LeaveGroup(await dates.TodayInAsync(of.BranchId, ct));
        await LogGroupingAsync([new PlanChange(ClassScheduleChangeKind.Ungrouped, of, of.Session.Plan, of.Session.HolderId)], ct);
    }

    /// <summary>One that was marked as Not held and set back is in its group again, with those that were left alone by it. As it was marked, that has no line. Another
    /// Room has one.</summary>
    public async Task ReturnToGroupAsync(SessionToSchedule of, CancellationToken ct)
    {
        PlanChange[] moved =
        [
            .. (await groups.ReturnAsync(of, ct)).Where(b => b.Before.RoomId != b.Of.Session.RoomId)
                .Select(b => new PlanChange(ClassScheduleChangeKind.Grouped, b.Of, b.Before, b.Of.Session.HolderId)),
        ];
        if (moved.Length == 0)
        {
            return;
        }

        // Whoever sets it back tells the guardians of the session itself.
        BranchWeek week = (await WeekOfAsync(of.BranchId, of.Session.PlannedDate, ct))!;
        if (await LogAsync(week, moved, ct) && IsClose(of.Session.PlannedDate, await dates.TodayInAsync(of.BranchId, ct)))
        {
            TellGuardians(moved.Select(m => m.Of).Where(o => o.Session != of.Session), week.First, isGone: false);
        }
    }

    /// <summary>Somebody else holds these, on the day that they have. Each approved week logs its own, and the teachers of it are told once: who held them and who
    /// does.</summary>
    /// <param name="changed">Sessions in force of one branch, each with a planned date and with who held it before.</param>
    public async Task LogHoldersAsync(IReadOnlyList<(SessionToSchedule Of, Guid HeldBefore)> changed, CancellationToken ct)
    {
        Guid branchId = changed[0].Of.BranchId;
        DateOnly today = await dates.TodayInAsync(branchId, ct);
        SchoolWeek shape = (await weeks.OfAsync(branchId, changed[0].Of.Session.PlannedDate!.Value, ct)).Shape;
        foreach (IGrouping<DateOnly, (SessionToSchedule Of, Guid HeldBefore)> week in changed.GroupBy(c => shape.FirstFrom(c.Of.Session.PlannedDate!.Value)).OrderBy(g => g.Key))
        {
            bool isApproved = await LogAsync(
                new BranchWeek(branchId, shape, shape.StartOfBreakBefore(week.Key), week.Key, shape.LastOf(week.Key), []),
                [.. week.Select(c => new PlanChange(ClassScheduleChangeKind.TeacherChanged, c.Of, c.Of.Session.Plan, c.HeldBefore))], ct);
            if (isApproved)
            {
                TellGuardians(week.Select(c => c.Of).Where(o => IsClose(o.Session.PlannedDate, today)), week.Key, isGone: false);
            }
        }
    }

    /// <summary>The session was marked as Not held, or set back. The log of the week does not have that, but it is a change of what the guardians read.</summary>
    public async Task TellOfOutcomeAsync(SessionToSchedule of, CancellationToken ct)
    {
        Session session = of.Session;
        if (IsClose(session.PlannedDate, await dates.TodayInAsync(of.BranchId, ct))
            && await WeekOfAsync(of.BranchId, session.PlannedDate, ct) is { } week && await schedules.ScheduleOfAsync(week, ct) is { IsApproved: true })
        {
            TellGuardians([of], session.IsPlanned ? week.First : session.PlannedDate!.Value, isGone: !session.IsPlanned);
        }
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
        await groups.FollowAsync(week.Week.BranchId, ct);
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
        BranchWeek week = (await WeekOfAsync(branchId, session.PlannedDate, ct))!;
        if (await LogAsync(week, [.. changes, .. await LeftAloneAsync(branchId, ct)], ct) && IsClose(session.PlannedDate, await dates.TodayInAsync(branchId, ct)))
        {
            TellGuardians(changes.Where(c => ChangesWhatIsRead(c.Before, c.HeldBefore, c.Of.Session)).Select(c => c.Of), week.First, isGone: false);
        }
    }

    /// <summary>The last ones of a group that others left with this change. That they are in none any more is a change of them too, on the same day.</summary>
    private async Task<IReadOnlyList<PlanChange>> LeftAloneAsync(Guid branchId, CancellationToken ct)
    {
        List<PlanChange> alone = [];
        foreach (Session last in await groups.FollowAsync(branchId, ct))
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
    /// <returns>Whether the week is approved.</returns>
    private async Task<bool> LogAsync(BranchWeek week, IReadOnlyList<PlanChange> changes, CancellationToken ct)
    {
        if (await schedules.ScheduleOfAsync(week, ct) is not { } schedule)
        {
            return false;
        }

        Touch(schedule);
        if (!schedule.IsApproved)
        {
            return false;
        }

        Dictionary<Guid, string> rooms = await NamesOfRoomsAsync(changes.SelectMany(c => new[] { c.Before.RoomId, c.Of.Session.RoomId }), ct);
        foreach (PlanChange change in changes)
        {
            (Session session, SessionService service, Guid studentId, _) = change.Of;
            db.ClassScheduleChanges.Add(ClassScheduleChange.OfSession(
                schedule, change.Kind, new ChangedSession(session.Id, studentId, service.ServiceNameAr, service.ServiceNameEn, session.Number), session.HolderId, change.HeldBefore,
                LoggedOf(change.Before), LoggedOf(session.Plan), UserId, clock.GetUtcNow()));
        }

        TellChanged(schedule, changes.SelectMany(c => new[] { c.HeldBefore, c.Of.Session.HolderId }));
        return true;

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

    private static bool IsClose(DateOnly? day, DateOnly today) => day >= today && day <= today.AddDays(DaysToTellGuardians);

    /// <summary>Whether the guardians read something else of it. They do not read its priority or its group.</summary>
    private static bool ChangesWhatIsRead(SessionPlan before, Guid heldBefore, Session now) =>
        before.Day != now.PlannedDate || before.RoomId != now.RoomId || heldBefore != now.HolderId;

    /// <summary>Once for each student, however many of their sessions these are. Whether the guardians are shown the sessions at all, and whether these wait for a
    /// decision, is asked when the message goes out.</summary>
    /// <param name="day">As <see cref="StudentWeekChanged.Day"/>, always of an approved week.</param>
    private void TellGuardians(IEnumerable<SessionToSchedule> of, DateOnly day, bool isGone)
    {
        foreach (IGrouping<Guid, SessionToSchedule> student in of.Where(o => !o.Session.IsHiddenFromGuardians).GroupBy(o => o.StudentId))
        {
            db.Outbox().Enqueue(new StudentWeekChanged(
                Guid.CreateVersion7(), clock.GetUtcNow(), student.Key, [.. student.Select(o => o.Session.Id)], day, isGone, UserId));
        }
    }

    private void TellChanged(ClassSchedule schedule, IEnumerable<Guid> teacherIds)
    {
        DateTimeOffset now = clock.GetUtcNow();
        db.Outbox().Enqueue(new ClassScheduleChanged(Guid.CreateVersion7(), now, schedule.BranchId, schedule.FirstDay, [.. teacherIds.Distinct()], UserId));
    }
}
