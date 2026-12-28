using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>What the guardians read of a week: the sessions of their child that have a day in it, once a Supervisor approved it, and only of an IEP that shows
/// them the sessions. Built by itself, never from the answer for the staff.</summary>
internal sealed class GuardianWeekReads(IepDbContext db, PlannedWeekReads schedules, ReschedulingReads rescheduling, IUserDirectory users)
{
    /// <summary>Null while no Supervisor approved the week: then the guardians read nothing of it.</summary>
    public async Task<ClassSchedule?> ApprovedAsync(BranchWeek week, CancellationToken ct) =>
        await schedules.ScheduleOfAsync(week, ct) is { IsApproved: true } schedule ? schedule : null;

    /// <summary>With the service of each, by day. Not one that was Not held, that a Supervisor hides, or that needs rescheduling. A session that never had a planned
    /// date is not of the plan.</summary>
    /// <param name="studentIds">All of them are in the branch of the week.</param>
    /// <param name="week">An approved one.</param>
    public async Task<IReadOnlyList<(Guid StudentId, Session Session, SessionService Service)>> SessionsAsync(
        IReadOnlyCollection<Guid> studentIds, BranchWeek week, CancellationToken ct)
    {
        var shown = (await db.Ieps.AsNoTracking().Where(i => studentIds.Contains(i.StudentId) && i.GuardianView != null).ToListAsync(ct))
            .Where(GuardianPart.ShowsSessions).ToDictionary(i => i.Id, i => i.StudentId);
        Guid[] iepIds = [.. shown.Keys];
        var found = await (
            from s in db.Sessions
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            where iepIds.Contains(v.IepId) && s.PlannedDate >= week.From && s.PlannedDate <= week.Last && s.Status != SessionStatus.NotHeld && !s.IsHiddenFromGuardians
            select new
            {
                Session = s, Service = v,
                HasRoomElsewhere = s.Status == SessionStatus.Planned && db.Rooms.Any(r => r.Id == s.RoomId && r.BranchId != week.BranchId),
            }).AsNoTracking().ToListAsync(ct);
        foreach (Session elsewhere in found.Where(f => f.HasRoomElsewhere).Select(f => f.Session))
        {
            elsewhere.LeaveRoom();
        }

        IReadOnlySet<Guid> waiting = await rescheduling.WaitingAsync(week.BranchId, [.. found.Select(f => f.Session).Where(s => s.IsPlanned).Select(s => s.Id)], ct);
        return
        [
            .. found.Where(f => !waiting.Contains(f.Session.Id)).OrderBy(f => f.Session.PlannedDate).ThenBy(f => f.Service.ServiceNameEn, StringComparer.Ordinal)
                .ThenBy(f => f.Service.Id).ThenBy(f => f.Session.Number).Select(f => (shown[f.Service.IepId], f.Session, f.Service)),
        ];
    }

    public async Task<IReadOnlyList<GuardianWeekDay>> DaysAsync(Guid studentId, BranchWeek week, CancellationToken ct)
    {
        if (await ApprovedAsync(week, ct) is not { } schedule)
        {
            return [];
        }

        IReadOnlyList<(Guid StudentId, Session Session, SessionService Service)> sessions = await SessionsAsync([studentId], week, ct);
        if (sessions.Count == 0)
        {
            return [];
        }

        var teachers = (await users.GetManyAsync(sessions.Select(s => s.Session.HolderId).Distinct(), ct))
            .ToDictionary(u => u.Id, u => new GuardianProvider(u.FullName, u.FullNameEn));
        Guid[] roomIds = [.. sessions.Select(s => s.Session.RoomId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> rooms = await db.Rooms.Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        IReadOnlyDictionary<Guid, DateOnly> first = await FirstDaysAsync(schedule, [.. sessions.Select(s => s.Session.Id)], ct);
        return
        [
            .. sessions.GroupBy(s => s.Session.PlannedDate!.Value).Select(day => new GuardianWeekDay(
                day.Key,
                [
                    .. day.Select(s => new GuardianWeekSession(
                        new IepText(s.Service.ServiceNameAr, s.Service.ServiceNameEn), teachers[s.Session.HolderId], s.Session.Minutes,
                        s.Session.RoomId is { } room ? rooms[room] : null,
                        first.TryGetValue(s.Session.Id, out DateOnly before) && before != day.Key ? before : null)),
                ])),
        ];
    }

    /// <summary>The day that each session had before it was first moved, by the log of the week. One that came back to it was not moved. A day in a week that was not
    /// approved is passed over: the guardians never read it. The log of an approved week has a line of each session that left it.</summary>
    private async Task<IReadOnlyDictionary<Guid, DateOnly>> FirstDaysAsync(ClassSchedule schedule, Guid[] sessionIds, CancellationToken ct)
    {
        var moves = await db.ClassScheduleChanges
            .Where(c => c.ClassScheduleId == schedule.Id && c.SessionId != null && sessionIds.Contains(c.SessionId.Value) && c.DayBefore != null && c.DayBefore != c.DayAfter
                && (c.Kind != ClassScheduleChangeKind.Placed || db.ClassScheduleChanges.Any(l =>
                    l.Kind == ClassScheduleChangeKind.Removed && l.SessionId == c.SessionId && l.DayBefore == c.DayBefore && l.DayAfter == c.DayAfter)))
            .OrderBy(c => c.ChangedAt).ThenBy(c => c.Id).Select(c => new { SessionId = c.SessionId!.Value, Day = c.DayBefore!.Value }).ToListAsync(ct);
        return moves.GroupBy(m => m.SessionId).ToDictionary(g => g.Key, g => g.First().Day);
    }
}

internal sealed class GetGuardianWeekValidator : AbstractValidator<GetGuardianWeekQuery>
{
    public GetGuardianWeekValidator() => RuleFor(q => q.Week).IsInTheCalendar();
}

/// <summary>For the same people as the page of the IEPs.</summary>
internal sealed class GetGuardianWeekHandler(IepAccess access, BranchWeekReads weeks, BranchDateReads dates, GuardianWeekReads reads)
    : IQueryHandler<GetGuardianWeekQuery, GuardianWeek>
{
    public async Task<Result<GuardianWeek>> HandleAsync(GetGuardianWeekQuery query, CancellationToken ct = default)
    {
        if (await access.OwnChildAsync(query.StudentId, ct) is not { } student)
        {
            return IepErrors.StudentNotFound;
        }

        DateOnly today = await dates.TodayAsync(student, ct);
        BranchWeek week = await weeks.OfAsync(student.BranchId, query.Week ?? today, ct);
        return new GuardianWeek(week.First, week.Last, today, await reads.DaysAsync(student.Id, week, ct));
    }
}

internal sealed class ListGuardianNextSessionsHandler(
    IStudentDirectory students, BranchWeekReads weeks, BranchDateReads dates, GuardianWeekReads reads, ICurrentUser user)
    : IQueryHandler<ListGuardianNextSessionsQuery, IReadOnlyList<GuardianNextSession>>
{
    public async Task<Result<IReadOnlyList<GuardianNextSession>>> HandleAsync(ListGuardianNextSessionsQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<StudentSummary> children = await students.GetAsync(await students.GetChildrenAsync(user.UserId ?? Guid.Empty, ct), ct);
        List<GuardianNextSession> next = [];
        foreach (IGrouping<Guid, Guid> branch in children.GroupBy(c => c.BranchId, c => c.Id))
        {
            DateOnly today = await dates.TodayInAsync(branch.Key, ct);
            BranchWeek week = await weeks.OfAsync(branch.Key, today, ct);
            if (await reads.ApprovedAsync(week, ct) is not null)
            {
                next.AddRange((await reads.SessionsAsync([.. branch], week, ct)).Where(s => s.Session.IsPlanned && s.Session.PlannedDate >= today)
                    .DistinctBy(s => s.StudentId).Select(s => new GuardianNextSession(
                        s.StudentId, s.Session.PlannedDate!.Value, new IepText(s.Service.ServiceNameAr, s.Service.ServiceNameEn))));
            }
        }

        return Result.Success<IReadOnlyList<GuardianNextSession>>(next);
    }
}
