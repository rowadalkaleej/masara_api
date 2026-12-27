using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Education.Contracts;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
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

/// <summary>Sessions as the API shows them.</summary>
internal sealed class SessionReads(IepReads ieps, ICurrentUser user)
{
    /// <summary>For the caller's own lists, which have only the sessions that they may record: they are the provider, and on the care team.</summary>
    public static readonly Func<Session, bool> Own = _ => true;

    /// <param name="services">Those of the sessions, by id.</param>
    /// <param name="mayRecord">Whether the caller may record this one (<see cref="StudentIepRights.MayRecord"/>).</param>
    public async Task<IReadOnlyList<IepSession>> ItemsAsync(
        IReadOnlyList<Session> sessions, IReadOnlyDictionary<Guid, ServiceOnIep> services, Func<Session, bool> mayRecord, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, IepPerson> people = sessions.Count == 0
            ? new Dictionary<Guid, IepPerson>()
            : await ieps.PeopleAsync(sessions.Select(s => s.ProviderId), ct);
        return [.. sessions.Select(s => ItemOf(s, services[s.SessionServiceId], mayRecord(s)))];

        IepSession ItemOf(Session s, ServiceOnIep on, bool may)
        {
            bool canChange = may && on.Iep.Status == IepStatus.Active;
            return new IepSession(
                s.Id, s.SessionServiceId, IepReads.Entry(on.Service.Entry), s.Number, on.Total, people[s.ProviderId], s.Minutes, s.PlannedDate,
                IsHidden(s, may) ? null : s.HeldDate, s.Status.ToString(), s.Priority.ToString(), s.ProviderId == user.UserId,
                CanStart: canChange && s.StartRefusal is null, CanRecord: canChange && s.RecordRefusal is null, s.Version);
        }
    }

    /// <summary>That it is a Draft is all that the others read of it. The one place for this rule.</summary>
    public static bool IsHidden(Session session, bool mayRecord) => session.Status == SessionStatus.Draft && !mayRecord;

    public static Dictionary<Guid, ServiceOnIep> On(IndividualPlan iep, IEnumerable<SessionService> services) =>
        services.ToDictionary(s => s.Id, s => new ServiceOnIep(s, iep));
}

internal sealed class GetIepSessionsHandler(
    IepDbContext db, IepAccess access, SessionReads sessions, IepReads ieps, IBranchCalendar calendar, BranchDateReads dates)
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
            return new IepSessionWeek(null, null, [], [], CanSetDays: false);
        }

        List<SessionService> services = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToListAsync(ct);
        Guid[] ids = [.. services.Select(s => s.Id)];
        var counts = await db.Sessions.Where(s => ids.Contains(s.SessionServiceId)).GroupBy(s => s.SessionServiceId)
            .Select(g => new { g.Key, All = g.Count(), WithDay = g.Count(s => s.PlannedDate != null), LastDay = g.Max(s => s.PlannedDate) })
            .ToDictionaryAsync(c => c.Key, ct);
        DateOnly today = await dates.TodayAsync(rights.Student!, ct);

        // A session can have a later day than the IEP: one that was reopened can end sooner than before.
        last = counts.Values.Select(c => c.LastDay).OfType<DateOnly>().Append(last).Max();
        DateOnly asked = query.Week ?? today;
        asked = asked < start ? start : asked > last ? last : asked;
        IReadOnlyList<BranchCalendarDay> around = await calendar.GetDaysAsync(rights.Student!.BranchId, asked.AddDays(-6), asked.AddDays(6), ct);
        var week = SchoolWeek.Of(around);
        DateOnly first = week.FirstFrom(asked);
        (DateOnly from, DateOnly to) = (week.StartOfBreakBefore(first), week.LastOf(first));

        List<Session> planned = await db.Sessions.AsNoTracking()
            .Where(s => ids.Contains(s.SessionServiceId) && s.PlannedDate >= from && s.PlannedDate <= to).ToListAsync(ct);
        ILookup<DateOnly?, IepSession> byDay = (await sessions.ItemsAsync(planned, SessionReads.On(iep, services), rights.MayRecord, ct))
            .OrderBy(s => s.Service.NameEn, StringComparer.Ordinal).ThenBy(s => s.SessionServiceId).ThenBy(s => s.Number).ToLookup(s => s.PlannedDate);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(services.Select(s => s.ProviderId), ct);
        bool canChange = rights.Right == IepRight.Change && iep.Status == IepStatus.Active;
        return new IepSessionWeek(
            first, to,
            [
                .. around.Where(d => d.Date >= from && d.Date <= to && (d.Date >= first || byDay.Contains(d.Date)))
                    .Select(d => new IepSessionDay(d.Date, d.IsSchoolDay, d.DayOffName, [.. byDay[d.Date]])),
            ],
            [
                .. IepServiceReads.InOrder(services, today).Select(s =>
                {
                    (int all, int withDay) = counts.TryGetValue(s.Id, out var count) ? (count.All, count.WithDay) : (0, 0);
                    return new IepServiceSessions(
                        s.Id, IepReads.Entry(s.Entry), people[s.ProviderId], s.TotalIn(iep.StartDate, iep.EndDate), all, withDay, all - withDay,
                        s.HasEnded(today), canChange && !s.HasEnded(today));
                }),
            ],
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
        return new PageResponse<IepSession>(await sessions.ItemsAsync(found, SessionReads.On(iep, [service]), rights.MayRecord, ct), page, size, total);
    }
}

/// <summary>Whose sessions the caller has in their own lists.</summary>
internal sealed class SessionStudentReads(IepDbContext db, IepAccess access)
{
    /// <summary>The students on whose care team the caller is with access now and whose Active IEP has one of these sessions, with that IEP by
    /// student.</summary>
    public async Task<(IReadOnlyList<StudentSummary> Students, IReadOnlyDictionary<Guid, IndividualPlan> Ieps)> OfAsync(
        IQueryable<Session> sessions, CancellationToken ct)
    {
        Dictionary<Guid, IndividualPlan> ieps = await db.Ieps.AsNoTracking()
            .Where(i => i.Status == IepStatus.Active && db.SessionServices.Any(v => v.IepId == i.Id && sessions.Any(s => s.SessionServiceId == v.Id)))
            .ToDictionaryAsync(i => i.StudentId, ct);
        return (ieps.Count == 0 ? [] : await access.WhereOnCareTeamAsync(ieps.Keys, ct), ieps);
    }
}

internal sealed class ListMyUnfinishedSessionsHandler(IepDbContext db, SessionStudentReads whose, SessionReads sessions, ICurrentUser user)
    : IQueryHandler<ListMyUnfinishedSessionsQuery, PageResponse<MyUnfinishedSession>>
{
    public async Task<Result<PageResponse<MyUnfinishedSession>>> HandleAsync(ListMyUnfinishedSessionsQuery query, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        (int page, int size) = PageResponse<MyUnfinishedSession>.Normalize(query.Page, query.PageSize);
        IQueryable<Session> unfinished = db.Sessions.AsNoTracking()
            .Where(s => s.ProviderId == me && (s.Status == SessionStatus.Draft || s.Status == SessionStatus.Incomplete));
        (IReadOnlyList<StudentSummary> students, IReadOnlyDictionary<Guid, IndividualPlan> ieps) = await whose.OfAsync(unfinished, ct);
        if (students.Count == 0)
        {
            return PageResponse<MyUnfinishedSession>.Empty(page, size, 0);
        }

        var byIep = students.ToDictionary(s => ieps[s.Id].Id);
        Guid[] iepIds = [.. byIep.Keys];
        var services = (await db.SessionServices.AsNoTracking().Where(v => iepIds.Contains(v.IepId)).ToListAsync(ct))
            .ToDictionary(v => v.Id, v => new ServiceOnIep(v, ieps[byIep[v.IepId].Id]));
        Guid[] serviceIds = [.. services.Keys];
        unfinished = unfinished.Where(s => serviceIds.Contains(s.SessionServiceId));
        int total = await unfinished.CountAsync(ct);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<MyUnfinishedSession>.Empty(page, size, total);
        }

        List<Session> found = await unfinished.Include(s => s.Results)
            .OrderBy(s => s.Status != SessionStatus.Draft).ThenBy(s => s.HeldDate).ThenBy(s => s.Id).Skip(skip).Take(size).ToListAsync(ct);
        IReadOnlyList<IepSession> items = await sessions.ItemsAsync(found, services, SessionReads.Own, ct);
        return new PageResponse<MyUnfinishedSession>(
        [
            .. found.Zip(items, (session, item) =>
            {
                Guid iep = services[session.SessionServiceId].Iep.Id;
                return new MyUnfinishedSession(
                    IepReads.StudentOf(byIep[iep]), iep, item, session.RunningSince,
                    session.Status == SessionStatus.Incomplete ? SessionRecordReads.MissingOf(session) : null);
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
        IQueryable<Session> mine = db.Sessions.AsNoTracking().Where(s => s.ProviderId == me);
        (IReadOnlyList<StudentSummary> students, IReadOnlyDictionary<Guid, IndividualPlan> ieps) = await whose.OfAsync(mine, ct);
        if (students.Count == 0 || !PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<MyStudentSessions>.Empty(page, size, students.Count);
        }

        StudentSummary[] shown = [.. students.OrderBy(s => s.FullNameAr, StringComparer.Ordinal).ThenBy(s => s.Id).Skip(skip).Take(size)];
        Guid[] iepIds = [.. shown.Select(s => ieps[s.Id].Id)];
        Dictionary<Guid, IndividualPlan> byId = shown.ToDictionary(s => ieps[s.Id].Id, s => ieps[s.Id]);
        var services = (await db.SessionServices.AsNoTracking().Where(s => iepIds.Contains(s.IepId)).ToListAsync(ct))
            .ToDictionary(s => s.Id, s => new ServiceOnIep(s, byId[s.IepId]));
        Dictionary<Guid, (int All, int WithoutDay, int WithDay)> counts = [];
        List<Session> next = [];

        // It is one date for all of them, or for a moment two or three when their branches are in different time zones.
        IReadOnlyDictionary<Guid, DateOnly> todays = await dates.TodayOfAsync(shown, clock.GetUtcNow(), ct);
        foreach (IGrouping<DateOnly, Guid> on in todays.GroupBy(t => t.Value, t => ieps[t.Key].Id))
        {
            (DateOnly today, Guid[] ids) = (on.Key, [.. on]);
            foreach (var count in await (
                from s in mine
                join v in db.SessionServices on s.SessionServiceId equals v.Id
                where ids.Contains(v.IepId)
                group s by v.IepId into g
                select new
                {
                    g.Key,
                    All = g.Count(),
                    WithoutDay = g.Count(s => s.PlannedDate == null),
                    WithDay = g.Count(s => s.PlannedDate >= today || s.PlannedDate != null && s.Status == SessionStatus.Planned),
                }).ToListAsync(ct))
            {
                counts.Add(count.Key, (count.All, count.WithoutDay, count.WithDay));
            }

            // What comes is first, so that days that nobody dealt with never crowd it out.
            next.AddRange(await db.Ieps.Where(i => ids.Contains(i.Id)).SelectMany(i => (
                from s in mine
                join v in db.SessionServices on s.SessionServiceId equals v.Id
                where v.IepId == i.Id && (s.PlannedDate >= today || s.PlannedDate != null && s.Status == SessionStatus.Planned)
                orderby s.PlannedDate < today, s.PlannedDate, v.ServiceNameEn, v.Id, s.Number
                select s).Take(MostWithDay)).ToListAsync(ct));
        }

        Guid[] serviceIds = [.. services.Keys];
        IQueryable<Session> undated = mine.Where(s => serviceIds.Contains(s.SessionServiceId) && s.PlannedDate == null && s.Status == SessionStatus.Planned);
        List<Session> nextWithoutDay = await (
            from first in undated.GroupBy(s => s.SessionServiceId).Select(g => new { SessionServiceId = g.Key, Number = g.Min(s => s.Number) })
            join s in undated on first equals new { s.SessionServiceId, s.Number }
            select s).ToListAsync(ct);

        ILookup<(Guid Iep, bool HasDay), IepSession> items = (await sessions.ItemsAsync([.. next, .. nextWithoutDay], services, SessionReads.Own, ct))
            .ToLookup(s => (services[s.SessionServiceId].Iep.Id, s.PlannedDate is not null));
        return new PageResponse<MyStudentSessions>(
        [
            .. shown.Select(s =>
            {
                Guid iep = ieps[s.Id].Id;
                (int all, int withoutDay, int withDay) = counts.GetValueOrDefault(iep);
                return new MyStudentSessions(
                    IepReads.StudentOf(s), iep, all, withoutDay, withDay,
                    [
                        .. items[(iep, true)].OrderBy(x => x.PlannedDate < todays[s.Id]).ThenBy(x => x.PlannedDate)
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

        int total = service.TotalIn(edit.Iep.StartDate, edit.Iep.EndDate)!.Value;

        // There can be more than the total says: recorded ones, and one of these whose start was undone.
        int more = Math.Max(await db.Sessions.CountAsync(s => s.SessionServiceId == service.Id, ct) - total, 0) + 1;
        return total + more > SessionService.MaxTotal ? IepErrors.SessionsAtLimit
            : await services.SaveAsync(
                found.Value, IepHistoryKind.ExtraSessionAdded, service.AddExtra(more, await ieps.NameAsync(service.ProviderId, ct)), null,
                now => new IepServiceChanged(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, edits.UserId), ct);
    }
}

internal sealed class SetPlannedDateHandler(
    IepDbContext db, SessionEditWrites edits, SessionReads sessions, IBranchCalendar calendar, BranchDateReads dates)
    : ICommandHandler<SetPlannedDateCommand, IepSession>
{
    public async Task<Result<IepSession>> HandleAsync(SetPlannedDateCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindAsync(
            command.SessionId, command.ExpectedVersion, (r, _) => r.Right == IepRight.Change, null, s => s.IsPlanned ? null : IepErrors.SessionNotPlanned, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Session session, ServiceOnIep on, StudentIepRights rights, _) = found.Value!;
        if (command.PlannedDate != session.PlannedDate)
        {
            if (command.PlannedDate is { } day && await RefusalOfAsync(day, on.Iep, rights.Student!, ct) is { } refused)
            {
                return refused;
            }

            await edits.LogAsync(
                found.Value, IepHistoryKind.PlannedDateChanged, "plannedDate", IepValue.Of(session.PlannedDate), IepValue.Of(command.PlannedDate), ct);
            session.PlanFor(command.PlannedDate, on.Service);
            await db.SaveChangesAsync(ct);
        }

        return (await sessions.ItemsAsync([session], SessionReads.On(on.Iep, [on.Service]), rights.MayRecord, ct))[0];
    }

    /// <summary>In the branch that the student is in now.</summary>
    private async Task<Error?> RefusalOfAsync(DateOnly day, IndividualPlan iep, StudentSummary student, CancellationToken ct)
    {
        if (day < await dates.TodayAsync(student, ct))
        {
            return IepErrors.SessionDayPast;
        }

        if (day > iep.LastSessionDay)
        {
            return IepErrors.SessionDayAfterEnd(iep.LastSessionDay.Value);
        }

        BranchCalendarDay at = await calendar.GetDayAsync(student.BranchId, day, ct);
        return !at.IsSchoolDay ? IepErrors.SessionDayNoSchool : at.DayOffName is { } name ? IepErrors.SessionDayOff(name) : null;
    }
}
