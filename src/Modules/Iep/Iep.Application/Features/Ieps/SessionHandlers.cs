using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Education.Contracts;
using Iep.Application.Features.Schedules;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>A session service with the IEP that it is on.</summary>
internal sealed record ServiceOnIep(SessionService Service, IndividualPlan Iep)
{
    /// <summary>Its total sessions.</summary>
    public int? Total => Service.TotalIn(Iep.StartDate, Iep.EndDate);
}

/// <summary>What the sessions of a service are shown with.</summary>
/// <param name="Rights">The caller's, to the student.</param>
/// <param name="Clock">Of the branch of the student.</param>
internal sealed record ServiceView(ServiceOnIep On, StudentIepRights Rights, BranchClock Clock);

/// <summary>Sessions as the API shows them.</summary>
internal sealed class SessionReads(IepDbContext db, IepReads ieps, BranchDateReads dates, ICurrentUser user)
{
    /// <param name="services">Those of the sessions, by id.</param>
    public async Task<IReadOnlyList<IepSession>> ItemsAsync(
        IReadOnlyList<Session> sessions, IReadOnlyDictionary<Guid, ServiceView> services, CancellationToken ct)
    {
        if (sessions.Count == 0)
        {
            return [];
        }

        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(
            sessions.SelectMany(s => new[] { s.ProviderId, s.SubstituteId, s.NotHeldBy }).OfType<Guid>(), ct);
        Guid[] complete = [.. sessions.Where(s => s.ChangeRefusal is null).Select(s => s.Id)];
        HashSet<Guid> waiting = complete.Length == 0 ? []
            : [.. await db.SessionChanges.Where(c => complete.Contains(c.SessionId) && c.Status == SessionChangeStatus.Waiting).Select(c => c.SessionId).ToListAsync(ct)];
        return [.. sessions.Select(s => ItemOf(s, services[s.SessionServiceId]))];

        IepSession ItemOf(Session s, ServiceView view)
        {
            (ServiceOnIep on, StudentIepRights rights, BranchClock clock) = view;
            bool isActive = on.Iep.Status == IepStatus.Active;
            bool records = isActive && rights.MayRecord(s);
            bool supervises = isActive && rights.Right == IepRight.Change;
            bool waits = waiting.Contains(s.Id);
            bool isChanged = s.ChangeRefusal is null && !waits;
            return new IepSession(
                s.Id, s.SessionServiceId, IepReads.Entry(on.Service.Entry), s.Number, on.Total, people[s.ProviderId], PersonOf(s.SubstituteId), s.Minutes,
                s.PlannedDate, IsHidden(s, rights) ? null : s.HeldDate, s.Status.ToString(), s.Priority.ToString(),
                s.NotHeldReason is { } reason ? new IepSessionNotHeld(reason.ToString(), s.NotHeldText, PersonOf(s.NotHeldBy), s.NotHeldAt!.Value) : null,
                IsEnteredLate: s.IsEnteredLate(clock.DateOf(s.SignedAt)), NeedsRecording: isActive && s.NeedsRecording(clock.Today),
                IsUnfinished: !on.Iep.IsOpen && s.IsInWork, HasWaitingChange: waits, s.IsHiddenFromGuardians,
                IsReadByGuardian: GuardianPart.ShowsSessions(on.Iep) && s.IsReadByGuardians, IsMine: s.HolderId == user.UserId,
                CanStart: records && s.StartRefusal is null, CanEnterAsHeld: records && s.EnterAsHeldRefusal(clock.Today) is null,
                CanRecord: records && s.RecordRefusal is null,
                CanMarkNotHeld: records && s.NotHeldRefusal is null, CanSetBack: records && s.SetBackRefusal is null,
                CanSetSubstitute: supervises && s.SubstituteRefusal is null, CanChange: supervises && isChanged,
                CanPropose: records && !supervises && isChanged, CanDecide: supervises && waits,
                CanSetGuardianView: rights.Right == IepRight.Change, s.Version);
        }

        IepPerson? PersonOf(Guid? id) => id is { } known ? people[known] : null;
    }

    /// <summary>That it is a Draft is all that the others read of it. The one place for this rule.</summary>
    public static bool IsHidden(Session session, StudentIepRights rights) => session.Status == SessionStatus.Draft && !rights.MayRecord(session);

    /// <summary>For <see cref="ItemsAsync"/>, the services of one IEP by id.</summary>
    public async Task<IReadOnlyDictionary<Guid, ServiceView>> ViewsAsync(
        IndividualPlan iep, IEnumerable<SessionService> services, StudentIepRights rights, CancellationToken ct)
    {
        BranchClock clock = await dates.ClockAsync(rights.Student!, ct);
        return services.ToDictionary(s => s.Id, s => new ServiceView(new ServiceOnIep(s, iep), rights, clock));
    }
}

internal sealed class GetIepSessionsHandler(
    IepDbContext db, IepAccess access, SessionReads sessions, IepReads ieps, WaitingChangeReads waitingChanges, BranchWeekReads weeks, BranchDateReads dates)
    : IQueryHandler<GetIepSessionsQuery, IepSessionWeek>
{
    public async Task<Result<IepSessionWeek>> HandleAsync(GetIepSessionsQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (rights.Right == IepRight.None)
        {
            return IepErrors.IepNotFound;
        }

        IndividualPlan iep = await db.Ieps.AsNoTracking().SingleAsync(i => i.Id == query.Id, ct);
        if (iep is not { StartDate: { } start, LastSessionDay: { } last })
        {
            return new IepSessionWeek(null, null, [], [], [], CanSetDays: false);
        }

        List<SessionService> services = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToListAsync(ct);
        Guid[] ids = [.. services.Select(s => s.Id)];
        var counts = await db.Sessions.Where(s => ids.Contains(s.SessionServiceId)).GroupBy(s => s.SessionServiceId)
            .Select(g => new
            {
                g.Key, All = g.Count(), WithDay = g.Count(s => s.PlannedDate != null), Held = g.Count(s => s.Status == SessionStatus.Complete),
                LastDay = g.Max(s => s.PlannedDate),
            }).ToDictionaryAsync(c => c.Key, ct);
        IReadOnlyList<WaitingChange> waiting = await waitingChanges.OfAsync(iep.Id, ct);
        DateOnly today = await dates.TodayAsync(rights.Student!, ct);

        // A session can have a later day than the IEP: one that was reopened can end sooner than before.
        last = counts.Values.Select(c => c.LastDay).OfType<DateOnly>().Append(last).Max();
        DateOnly asked = query.Week ?? today;
        asked = asked < start ? start : asked > last ? last : asked;
        BranchWeek week = await weeks.OfAsync(rights.Student!.BranchId, asked, ct);
        (DateOnly from, DateOnly first, DateOnly to) = (week.From, week.First, week.Last);

        List<Session> planned = await db.Sessions.AsNoTracking()
            .Where(s => ids.Contains(s.SessionServiceId) && s.PlannedDate >= from && s.PlannedDate <= to).ToListAsync(ct);
        ILookup<DateOnly?, IepSession> byDay = (await sessions.ItemsAsync(planned, await sessions.ViewsAsync(iep, services, rights, ct), ct))
            .OrderBy(s => s.Service.NameEn, StringComparer.Ordinal).ThenBy(s => s.SessionServiceId).ThenBy(s => s.Number).ToLookup(s => s.PlannedDate);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(services.Select(s => s.ProviderId).Concat(waiting.Select(c => c.By)), ct);
        bool canChange = rights.Right == IepRight.Change && iep.Status == IepStatus.Active;
        return new IepSessionWeek(
            first, to,
            [
                .. week.Days.Where(d => d.Date >= first || byDay.Contains(d.Date))
                    .Select(d => new IepSessionDay(d.Date, d.IsSchoolDay, d.DayOffNameAr, d.DayOffNameEn, [.. byDay[d.Date]])),
            ],
            [
                .. IepServiceReads.InOrder(services, today).Select(s =>
                {
                    (int all, int withDay, int held) = counts.TryGetValue(s.Id, out var count) ? (count.All, count.WithDay, count.Held) : (0, 0, 0);
                    return new IepServiceSessions(
                        s.Id, IepReads.Entry(s.Entry), people[s.ProviderId], s.TotalIn(iep.StartDate, iep.EndDate), all, withDay, all - withDay, held,
                        s.HasEnded(today), canChange && !s.HasEnded(today));
                }),
            ],
            [.. waiting.Select(c => new IepWaitingChange(c.SessionId, c.Id, IepReads.Entry(c.Service), c.Number, c.HeldDate, people[c.By], c.At, c.IsOfFile))],
            canChange);
    }
}

internal sealed class ListUndatedSessionsHandler(IepDbContext db, IepAccess access, SessionReads sessions)
    : IQueryHandler<ListUndatedSessionsQuery, PageResponse<IepSession>>
{
    public async Task<Result<PageResponse<IepSession>>> HandleAsync(ListUndatedSessionsQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (rights.Right == IepRight.None)
        {
            return IepErrors.IepNotFound;
        }

        if (await db.SessionServices.AsNoTracking().SingleOrDefaultAsync(s => s.Id == query.SessionServiceId && s.IepId == query.Id, ct) is not { } service)
        {
            return IepErrors.ServiceNotFound;
        }

        (int page, int size) = PageResponse<IepSession>.Normalize(query.Page, query.PageSize);
        IQueryable<Session> undated = db.Sessions.AsNoTracking().Where(s => s.SessionServiceId == service.Id && s.PlannedDate == null);
        int total = await undated.CountAsync(ct);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<IepSession>.Empty(page, size, total);
        }

        IndividualPlan iep = await db.Ieps.AsNoTracking().SingleAsync(i => i.Id == query.Id, ct);
        List<Session> found = await undated.OrderBy(s => s.Number).Skip(skip).Take(size).ToListAsync(ct);
        return new PageResponse<IepSession>(await sessions.ItemsAsync(found, await sessions.ViewsAsync(iep, [service], rights, ct), ct), page, size, total);
    }
}

/// <summary>Whose sessions the caller has in their own lists.</summary>
internal sealed class SessionStudentReads(IepDbContext db, IepAccess access)
{
    /// <summary>What the caller may do for the students on whose care team they are with access now and whose Active IEP has one of these sessions, with
    /// that IEP by student.</summary>
    public async Task<(IReadOnlyList<StudentIepRights> Students, IReadOnlyDictionary<Guid, IndividualPlan> Ieps)> OfAsync(
        IQueryable<Session> sessions, CancellationToken ct)
    {
        Dictionary<Guid, IndividualPlan> ieps = await db.Ieps.AsNoTracking()
            .Where(i => i.Status == IepStatus.Active && db.SessionServices.Any(v => v.IepId == i.Id && sessions.Any(s => s.SessionServiceId == v.Id)))
            .ToDictionaryAsync(i => i.StudentId, ct);
        return (ieps.Count == 0 ? [] : await access.OnCareTeamsAsync(ieps.Keys, ct), ieps);
    }

    /// <summary>What the sessions of these students are shown with, by the id of their service.</summary>
    /// <param name="ieps">By student.</param>
    /// <param name="clocks">By student.</param>
    public async Task<IReadOnlyDictionary<Guid, ServiceView>> ViewsAsync(
        IReadOnlyCollection<StudentIepRights> students, IReadOnlyDictionary<Guid, IndividualPlan> ieps, IReadOnlyDictionary<Guid, BranchClock> clocks,
        CancellationToken ct)
    {
        var byIep = students.ToDictionary(r => ieps[r.Student!.Id].Id);
        Guid[] iepIds = [.. byIep.Keys];
        return (await db.SessionServices.AsNoTracking().Where(v => iepIds.Contains(v.IepId)).ToListAsync(ct)).ToDictionary(v => v.Id, v =>
        {
            StudentIepRights rights = byIep[v.IepId];
            return new ServiceView(new ServiceOnIep(v, ieps[rights.Student!.Id]), rights, clocks[rights.Student.Id]);
        });
    }
}

internal sealed class ListMySessionsNeedingActionHandler(
    IepDbContext db, SessionStudentReads whose, SessionReads sessions, SessionFormReads forms, BranchDateReads dates, ICurrentUser user, TimeProvider clock)
    : IQueryHandler<ListMySessionsNeedingActionQuery,PageResponse<SessionNeedingAction>>
{
    public async Task<Result<PageResponse<SessionNeedingAction>>> HandleAsync(ListMySessionsNeedingActionQuery query, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        (int page, int size) = PageResponse<SessionNeedingAction>.Normalize(query.Page, query.PageSize);
        DateTimeOffset now = clock.GetUtcNow();
        IQueryable<Session> mine = db.Sessions.AsNoTracking().Where(Session.HeldBy(me));
        IQueryable<Session> inWork = mine.Where(Session.InWork);

        // Which students they are says which branches, and so which day it is. Until then a day counts that has passed anywhere.
        (IReadOnlyList<StudentIepRights> students, IReadOnlyDictionary<Guid, IndividualPlan> ieps) =
            await whose.OfAsync(inWork.Concat(mine.Where(Session.NeedsRecordingOn(BranchDateReads.LatestDate(now)))), ct);
        if (students.Count == 0)
        {
            return PageResponse<SessionNeedingAction>.Empty(page, size, 0);
        }

        IReadOnlyDictionary<Guid, ServiceView> services = await whose.ViewsAsync(
            students, ieps, await dates.ClocksOfAsync(students.Select(r => r.Student!), now, ct), ct);
        IQueryable<Guid> ids = inWork.Select(s => s.Id);
        foreach (IGrouping<DateOnly, Guid> on in services.GroupBy(v => v.Value.Clock.Today, v => v.Key))
        {
            Guid[] there = [.. on];
            ids = ids.Concat(mine.Where(Session.NeedsRecordingOn(on.Key)).Where(s => there.Contains(s.SessionServiceId)).Select(s => s.Id));
        }

        Guid[] serviceIds = [.. services.Keys];
        IQueryable<Session> needing = db.Sessions.AsNoTracking().Where(s => serviceIds.Contains(s.SessionServiceId) && ids.Contains(s.Id));
        int total = await needing.CountAsync(ct);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<SessionNeedingAction>.Empty(page, size, total);
        }

        List<Session> found = await needing.Include(s => s.Results).Include(s => s.Answers).AsSplitQuery()
            .OrderBy(s => s.Status == SessionStatus.Planned ? 0 : s.Status == SessionStatus.Draft ? 1 : 2)
            .ThenBy(s => s.Status == SessionStatus.Planned ? s.PlannedDate : s.HeldDate).ThenBy(s => s.Id).Skip(skip).Take(size).ToListAsync(ct);
        IReadOnlyList<IepSession> items = await sessions.ItemsAsync(found, services, ct);
        IReadOnlyDictionary<Guid, FormOfSession> asked = await forms.OfAsync(
            [.. found.Where(s => s.Status == SessionStatus.Incomplete).Select(s => (s, services[s.SessionServiceId].On.Iep.Id))], ct);
        return new PageResponse<SessionNeedingAction>(
        [
            .. found.Zip(items, (session, item) =>
            {
                ServiceView view = services[session.SessionServiceId];
                return new SessionNeedingAction(
                    IepReads.StudentOf(view.Rights.Student!), view.On.Iep.Id, item, session.RunningSince, session.IsLeftOpenTooLong(now),
                    asked.TryGetValue(session.Id, out FormOfSession? form) ? [.. session.MissingWith(form.Form).Select(m => m.ToString())] : null);
            }),
        ], page, size, total);
    }
}

internal sealed class ListMySessionsHandler(
    IepDbContext db, SessionStudentReads whose, SessionReads sessions, BranchDateReads dates, ICurrentUser user, TimeProvider clock)
    : IQueryHandler<ListMySessionsQuery, PageResponse<MyStudentSessions>>
{
    /// <summary>Of one student. The rest is on the IEP.</summary>
    private const int MostWithDay = 20;

    public async Task<Result<PageResponse<MyStudentSessions>>> HandleAsync(ListMySessionsQuery query, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        (int page, int size) = PageResponse<MyStudentSessions>.Normalize(query.Page, query.PageSize);
        IQueryable<Session> mine = db.Sessions.AsNoTracking().Where(Session.HeldBy(me));
        (IReadOnlyList<StudentIepRights> students, IReadOnlyDictionary<Guid, IndividualPlan> ieps) = await whose.OfAsync(mine, ct);
        if (students.Count == 0 || !PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<MyStudentSessions>.Empty(page, size, students.Count);
        }

        StudentIepRights[] onPage =
        [
            .. students.OrderBy(r => PersonSort.Key(query.Sort, r.Student!.FullNameAr, r.Student!.FullNameEn), StringComparer.Ordinal).ThenBy(r => r.Student!.Id)
                .Skip(skip).Take(size),
        ];
        StudentSummary[] shown = [.. onPage.Select(r => r.Student!)];
        Guid[] iepIds = [.. shown.Select(s => ieps[s.Id].Id)];
        IReadOnlyDictionary<Guid, BranchClock> clocks = await dates.ClocksOfAsync(shown, clock.GetUtcNow(), ct);
        IReadOnlyDictionary<Guid, ServiceView> services = await whose.ViewsAsync(onPage, ieps, clocks, ct);
        IQueryable<Session> planned = mine.Where(s => s.Status == SessionStatus.Planned);
        var counts = (await (
            from s in mine
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            where iepIds.Contains(v.IepId)
            group s by v.IepId into g
            select new
            {
                g.Key,
                All = g.Count(),
                WithoutDay = g.Count(s => s.Status == SessionStatus.Planned && s.PlannedDate == null),
                WithDay = g.Count(s => s.Status == SessionStatus.Planned && s.PlannedDate != null),
            }).ToListAsync(ct)).ToDictionary(c => c.Key, c => (c.All, c.WithoutDay, c.WithDay));
        List<Session> next = [];

        // It is one date for all of them, or for a moment two or three when their branches are in different time zones.
        foreach (IGrouping<DateOnly, Guid> on in clocks.GroupBy(c => c.Value.Today, c => ieps[c.Key].Id))
        {
            (DateOnly today, Guid[] ids) = (on.Key, [.. on]);

            // What comes is first, so that days that nobody dealt with never crowd it out.
            next.AddRange(await db.Ieps.Where(i => ids.Contains(i.Id)).SelectMany(i => (
                from s in planned
                join v in db.SessionServices on s.SessionServiceId equals v.Id
                where v.IepId == i.Id && s.PlannedDate != null
                orderby s.PlannedDate < today, s.PlannedDate, v.ServiceNameEn, v.Id, s.Number
                select s).Take(MostWithDay)).ToListAsync(ct));
        }

        Guid[] serviceIds = [.. services.Keys];
        IQueryable<Session> undated = planned.Where(s => serviceIds.Contains(s.SessionServiceId) && s.PlannedDate == null);
        List<Session> nextWithoutDay = await (
            from first in undated.GroupBy(s => s.SessionServiceId).Select(g => new { SessionServiceId = g.Key, Number = g.Min(s => s.Number) })
            join s in undated on first equals new { s.SessionServiceId, s.Number }
            select s).ToListAsync(ct);

        ILookup<(Guid Iep, bool HasDay), IepSession> items = (await sessions.ItemsAsync([.. next, .. nextWithoutDay], services, ct))
            .ToLookup(s => (services[s.SessionServiceId].On.Iep.Id, s.PlannedDate is not null));
        return new PageResponse<MyStudentSessions>(
        [
            .. shown.Select(s =>
            {
                Guid iep = ieps[s.Id].Id;
                (int all, int withoutDay, int withDay) = counts.GetValueOrDefault(iep);
                return new MyStudentSessions(
                    IepReads.StudentOf(s), iep, all, withoutDay, withDay,
                    [
                        .. items[(iep, true)].OrderBy(x => x.PlannedDate < clocks[s.Id].Today).ThenBy(x => x.PlannedDate)
                            .ThenBy(x => x.Service.NameEn, StringComparer.Ordinal).ThenBy(x => x.SessionServiceId).ThenBy(x => x.Number),
                    ],
                    [.. items[(iep, false)].OrderBy(x => x.Service.NameEn, StringComparer.Ordinal).ThenBy(x => x.SessionServiceId)]);
            }),
        ], page, size, students.Count);
    }
}

internal sealed class AddExtraSessionHandler(IepDbContext db, IepServiceWrites services, BranchDateReads dates, IepReads ieps, IepEditWrites edits)
    : ICommandHandler<AddExtraSessionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddExtraSessionCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<SessionService>> found = await services.FindSessionServiceAsync(command.Id, command.SessionServiceId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, SessionService service) = found.Value!;
        if (edit.Iep.Status != IepStatus.Active)
        {
            return IepErrors.SessionsOnActiveOnly;
        }

        if (service.HasEnded(await dates.TodayAsync(edit.Rights.Student!, ct)))
        {
            return IepErrors.ServiceEnded;
        }

        // There can be more than the total says.
        int most = Math.Max(
            service.TotalIn(edit.Iep.StartDate, edit.Iep.EndDate)!.Value, await db.Sessions.CountAsync(s => s.SessionServiceId == service.Id, ct));
        return most >= SessionService.MaxTotal ? IepErrors.SessionsAtLimit
            : await services.SaveAsync(
                found.Value, IepHistoryKind.ExtraSessionAdded, service.AddExtra(await ieps.NameAsync(service.ProviderId, ct)), null,
                now => new IepServiceChanged(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, edits.UserId), ct,
                SessionNumber.OneMore);
    }
}

/// <summary>From the IEP. The day is one of the same Class Schedule, so it obeys the same checks, and in an approved week it is a change of that.</summary>
internal sealed class SetPlannedDateHandler(
    IepDbContext db, SessionEditWrites edits, SessionReads sessions, SessionRecordReads records, ScheduledSessionReads scheduled, PlanningChecks checks,
    ClassScheduleWrites schedules, CareTeamReads careTeams, IBranchCalendar calendar, BranchDateReads dates)
    : ICommandHandler<SetPlannedDateCommand, IepSession>
{
    public async Task<Result<IepSession>> HandleAsync(SetPlannedDateCommand command, CancellationToken ct = default)
    {
        // The lock of the branch comes before that of the student, who can move until both are taken.
        Guid? branchId = await schedules.LockBranchOfAsync(await records.IepOfAsync(command.SessionId, ct), ct);
        Result<SessionToChange> found = await edits.FindToChangeAsync(command.SessionId, command.ExpectedVersion, s => s.PlanRefusal, alsoEnded: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Session session, ServiceOnIep on, StudentIepRights rights, _) = found.Value!;
        if (rights.Student!.BranchId != branchId)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (command.HolderId is { } holder && !(await careTeams.WithAccessAsync(rights.Student, ct)).Contains(holder))
        {
            return IepErrors.SubstituteNotOnCareTeam;
        }

        SessionPlan plan = session.Plan with { Day = command.PlannedDate, RoomId = command.PlannedDate is null ? null : session.RoomId };
        if (plan != session.Plan)
        {
            int? order = null;
            if (plan.Day is { } day)
            {
                IReadOnlyList<ScheduledSession> onDay = await scheduled.InAsync(rights.Student.BranchId, day, day, ct);
                SessionToPlan wanted = new(session.Id, command.HolderId ?? session.HolderOn(day, on.Service), rights.Student.Id, session.Minutes, on.Iep.LastSessionDay);
                PlanningDays planning = await checks.OfAsync(
                    rights.Student.BranchId, await dates.TodayAsync(rights.Student, ct), await calendar.GetDaysAsync(rights.Student.BranchId, day, day, ct),
                    onDay, [wanted.TeacherId], ct);
                if (planning.RefusalOf(wanted, day, plan.RoomId) is { } refused)
                {
                    return refused;
                }

                order = DayList.NextOrder(onDay.Where(s => s.Session.HolderId == wanted.TeacherId).Select(s => s.Entry));
            }

            Guid? substitute = session.SubstituteId;
            await schedules.PlanAsync(new SessionToSchedule(session, on.Service, rights.Student.Id, rights.Student.BranchId), plan, order, ct, command.HolderId);
            if (command.HolderId is not null && session.SubstituteId != substitute)
            {
                await edits.LogSubstituteAsync(found.Value!, substitute, ct);
            }

            await db.SaveChangesAsync(ct);
        }

        return (await sessions.ItemsAsync([session], await sessions.ViewsAsync(on.Iep, [on.Service], rights, ct), ct))[0];
    }
}
