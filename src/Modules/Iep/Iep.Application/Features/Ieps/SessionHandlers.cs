using BuildingBlocks;
using BuildingBlocks.Concurrency;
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

/// <summary>Sessions as the API shows them.</summary>
internal sealed class SessionReads(IepReads ieps, ICurrentUser user)
{
    /// <param name="services">Those of the sessions, by id, each with its total.</param>
    public async Task<IReadOnlyList<IepSession>> ItemsAsync(
        IReadOnlyList<Session> sessions, IReadOnlyDictionary<Guid, (SessionService Service, int? Total)> services, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, IepPerson> people = sessions.Count == 0
            ? new Dictionary<Guid, IepPerson>()
            : await ieps.PeopleAsync(sessions.Select(s => s.ProviderId), ct);
        return
        [
            .. sessions.Select(s => new IepSession(
                s.Id, s.SessionServiceId, IepReads.Entry(services[s.SessionServiceId].Service.Entry), s.Number, services[s.SessionServiceId].Total,
                people[s.ProviderId], s.Minutes, s.PlannedDate, s.Status.ToString(), s.Priority.ToString(), s.ProviderId == user.UserId, s.Version)),
        ];
    }

    /// <summary>Each with its total in this IEP.</summary>
    public static Dictionary<Guid, (SessionService Service, int? Total)> WithTotals(IEnumerable<SessionService> services, IndividualPlan iep) =>
        services.ToDictionary(s => s.Id, s => (s, s.TotalIn(iep.StartDate, iep.EndDate)));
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
        ILookup<DateOnly?, IepSession> byDay = (await sessions.ItemsAsync(planned, SessionReads.WithTotals(services, iep), ct))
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
        if ((await access.ToIepAsync(query.Id, ct)).Right == IepRight.None)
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
        return new PageResponse<IepSession>(await sessions.ItemsAsync(found, SessionReads.WithTotals([service], iep), ct), page, size, total);
    }
}

internal sealed class ListMySessionsHandler(IepDbContext db, IepAccess access, SessionReads sessions, BranchDateReads dates, ICurrentUser user, TimeProvider clock)
    : IQueryHandler<ListMySessionsQuery, PageResponse<MyStudentSessions>>
{
    /// <summary>Of one student. The rest is on the IEP.</summary>
    private const int MostWithDay = 20;

    public async Task<Result<PageResponse<MyStudentSessions>>> HandleAsync(ListMySessionsQuery query, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        (int page, int size) = PageResponse<MyStudentSessions>.Normalize(query.Page, query.PageSize);
        IQueryable<Session> mine = db.Sessions.AsNoTracking().Where(s => s.ProviderId == me);
        Dictionary<Guid, IndividualPlan> ieps = await db.Ieps.AsNoTracking()
            .Where(i => i.Status == IepStatus.Active && db.SessionServices.Any(v => v.IepId == i.Id && mine.Any(s => s.SessionServiceId == v.Id)))
            .ToDictionaryAsync(i => i.StudentId, ct);
        IReadOnlyList<StudentSummary> students = ieps.Count == 0 ? [] : await access.WhereOnCareTeamAsync(ieps.Keys, ct);
        if (students.Count == 0 || !PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<MyStudentSessions>.Empty(page, size, students.Count);
        }

        StudentSummary[] shown = [.. students.OrderBy(s => s.FullNameAr, StringComparer.Ordinal).ThenBy(s => s.Id).Skip(skip).Take(size)];
        Guid[] iepIds = [.. shown.Select(s => ieps[s.Id].Id)];
        Dictionary<Guid, IndividualPlan> byId = shown.ToDictionary(s => ieps[s.Id].Id, s => ieps[s.Id]);
        var services = (await db.SessionServices.AsNoTracking().Where(s => iepIds.Contains(s.IepId)).ToListAsync(ct))
            .GroupBy(s => s.IepId).SelectMany(g => SessionReads.WithTotals(g, byId[g.Key])).ToDictionary(s => s.Key, s => s.Value);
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

        ILookup<Guid, IepSession> items = (await sessions.ItemsAsync(next, services, ct)).ToLookup(s => services[s.SessionServiceId].Service.IepId);
        return new PageResponse<MyStudentSessions>(
        [
            .. shown.Select(s =>
            {
                Guid iep = ieps[s.Id].Id;
                (int all, int withoutDay, int withDay) = counts.GetValueOrDefault(iep);
                return new MyStudentSessions(
                    IepReads.StudentOf(s), iep, all, withoutDay, withDay,
                    [
                        .. items[iep].OrderBy(x => x.PlannedDate < todays[s.Id]).ThenBy(x => x.PlannedDate).ThenBy(x => x.Service.NameEn, StringComparer.Ordinal)
                            .ThenBy(x => x.SessionServiceId).ThenBy(x => x.Number),
                    ]);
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

        // More can be recorded than a calculated total says.
        int recorded = await db.Sessions.CountAsync(s => s.SessionServiceId == service.Id && s.Status != SessionStatus.Planned, ct);
        int more = Math.Max(recorded - total, 0) + 1;
        return total + more > SessionService.MaxTotal ? IepErrors.SessionsAtLimit
            : await services.SaveAsync(
                found.Value, IepHistoryKind.ExtraSessionAdded, service.AddExtra(more, await ieps.NameAsync(service.ProviderId, ct)), null,
                now => new IepServiceChanged(Guid.CreateVersion7(), now, edit.Iep.Id, edit.Iep.StudentId, service.Id, IsSessionService: true, edits.UserId), ct);
    }
}

/// <summary>A change of the session and not of the IEP: it has a line in the history of the IEP, and neither moves its version nor tells
/// anybody.</summary>
internal sealed class SetPlannedDateHandler(
    IepDbContext db, IepAccess access, SessionReads sessions, IepReads ieps, IBranchCalendar calendar, BranchDateReads dates, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<SetPlannedDateCommand, IepSession>
{
    public async Task<Result<IepSession>> HandleAsync(SetPlannedDateCommand command, CancellationToken ct = default)
    {
        Guid iepId = await db.Sessions.Where(s => s.Id == command.SessionId)
            .Join(db.SessionServices, s => s.SessionServiceId, v => v.Id, (s, v) => v.IepId).SingleOrDefaultAsync(ct);
        StudentIepRights rights = await access.LockIepAsync(iepId, ct);
        if (rights.Right == IepRight.None)
        {
            return IepErrors.SessionNotFound;
        }

        if (IepAccess.RefusalOf(rights, rights.Right == IepRight.Change) is { } refusal)
        {
            return refusal;
        }

        // A lower total can have removed it while this waited for the lock.
        if (await db.Sessions.SingleOrDefaultAsync(s => s.Id == command.SessionId, ct) is not { } session)
        {
            return IepErrors.SessionNotFound;
        }

        IndividualPlan iep = await db.Ieps.AsNoTracking().SingleAsync(i => i.Id == iepId, ct);
        if (iep.Status != IepStatus.Active)
        {
            return iep.IsOpen ? IepErrors.SessionsOnActiveOnly : IepErrors.IepNotOpen;
        }

        if (!session.IsPlanned)
        {
            return IepErrors.SessionNotPlanned;
        }

        if (command.ExpectedVersion is { } expected && expected != session.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        SessionService service = await db.SessionServices.AsNoTracking().SingleAsync(s => s.Id == session.SessionServiceId, ct);
        if (command.PlannedDate != session.PlannedDate)
        {
            if (command.PlannedDate is { } day && await RefusalOfAsync(day, iep, rights.Student!, ct) is { } refused)
            {
                return refused;
            }

            IepValue of = service.Named(await ieps.NameAsync(service.ProviderId, ct));
            IepChange change = new(
                "plannedDate", IepValue.Of(session.PlannedDate), IepValue.Of(command.PlannedDate),
                new IepValue(null, $"{of.Ar}, {session.Number}", $"{of.En}, {session.Number}"));
            session.PlanFor(command.PlannedDate, service);
            db.History.Add(IepHistoryEntry.Of(iep.Id, IepHistoryKind.PlannedDateChanged, [change], user.UserId, clock.GetUtcNow()));
            await db.SaveChangesAsync(ct);
        }

        return (await sessions.ItemsAsync([session], SessionReads.WithTotals([service], iep), ct))[0];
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
