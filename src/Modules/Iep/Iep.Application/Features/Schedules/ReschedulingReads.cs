using System.Globalization;
using Education.Contracts;
using Iep.Application.Features.Ieps;
using Iep.Domain.Absences;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>Why the day of a session can no longer hold.</summary>
/// <param name="Since">When it came to be so; null when nothing says it.</param>
/// <param name="TimeOffId">The Day off or the absence; null for every other reason.</param>
/// <param name="DayOffNameAr">Only of a Day off. The same for <paramref name="DayOffNameEn"/>.</param>
internal sealed record ReschedulingCause(ReschedulingReason Reason, DateTimeOffset? Since, Guid? TimeOffId = null, string? DayOffNameAr = null, string? DayOffNameEn = null);

/// <summary>A session that needs rescheduling (glossary: Needs rescheduling).</summary>
/// <param name="Causes">At least one.</param>
/// <param name="WaitingSince">The day in the branch on which the first of the causes that still hold came to be; null when nothing says it.</param>
internal sealed record SessionToReschedule(
    Session Session, SessionService Service, ScheduledIep Iep, StudentSummary Student, IReadOnlyList<ReschedulingCause> Causes, DateOnly? WaitingSince)
{
    public bool Has(ReschedulingReason reason) => Causes.Any(c => c.Reason == reason);
}

/// <summary>The one rule for which sessions need rescheduling: the Planned ones of an Active IEP, with a day from today on that can no longer hold. It is worked
/// out from the causes as they are now, so nothing has to be undone when one of them goes. However many sessions, it is a fixed number of queries.</summary>
internal sealed class ReschedulingReads(
    IepDbContext db, IStudentDirectory students, CareTeamReads careTeams, IBranchCalendar calendar, ScheduledSessionReads scheduled, PlanningChecks checks,
    BranchDateReads dates)
{
    /// <summary>Those of the students who are in the branch now: the High ones first, then the Normal and the Low ones, and in each by day.</summary>
    public Task<IReadOnlyList<SessionToReschedule>> InAsync(Guid branchId, CancellationToken ct) => AmongAsync(branchId, db.Sessions, ct);

    /// <summary>This one; null when it needs no rescheduling, or its student is not in the branch.</summary>
    public async Task<SessionToReschedule?> FindAsync(Guid branchId, Guid sessionId, CancellationToken ct) =>
        (await AmongAsync(branchId, db.Sessions.Where(s => s.Id == sessionId), ct)).SingleOrDefault();

    /// <summary>Which of these need it. The guardians are not shown them while they do.</summary>
    public async Task<IReadOnlySet<Guid>> WaitingAsync(Guid branchId, IReadOnlyCollection<Guid> sessionIds, CancellationToken ct) =>
        sessionIds.Count == 0 ? new HashSet<Guid>()
            : (await AmongAsync(branchId, db.Sessions.Where(s => sessionIds.Contains(s.Id)), ct)).Select(w => w.Session.Id).ToHashSet();

    private async Task<IReadOnlyList<SessionToReschedule>> AmongAsync(Guid branchId, IQueryable<Session> sessions, CancellationToken ct)
    {
        Guid[] inBranch = [.. await students.GetIdsInBranchAsync(branchId, ct)];
        DateOnly today = await dates.TodayInAsync(branchId, ct);
        var rows = await (
            from s in sessions
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            join i in db.Ieps on v.IepId equals i.Id
            where s.Status == SessionStatus.Planned && s.PlannedDate >= today && i.Status == IepStatus.Active && inBranch.Contains(i.StudentId)
            select new
            {
                Session = s, Service = v, i.StudentId, i.Status, i.EndDate, i.GraceDays,
                HasRoomElsewhere = db.Rooms.Any(r => r.Id == s.RoomId && r.BranchId != branchId),
            }).AsNoTracking().ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        foreach (Session elsewhere in rows.Where(r => r.HasRoomElsewhere).Select(r => r.Session))
        {
            elsewhere.LeaveRoom();
        }

        var days = (await calendar.GetDaysAsync(branchId, today, rows.Max(r => r.Session.PlannedDate!.Value), ct)).ToDictionary(d => d.Date);
        ILookup<Guid, TeacherAbsence> absences = (await db.TeacherAbsences.AsNoTracking().Where(a => a.BranchId == branchId && a.EndDate >= today).ToListAsync(ct))
            .ToLookup(a => a.TeacherId);
        IReadOnlyList<StudentSummary> known = await students.GetAsync(rows.Select(r => r.StudentId).Distinct(), ct);
        var byId = known.ToDictionary(s => s.Id);
        ILookup<Guid, Guid> withAccess = await careTeams.WithAccessAsync(known, ct);
        IReadOnlySet<Guid> tooLong = await TooLongAsync(branchId, today, [.. rows.Select(r => r.Session).Where(s => s.HolderInDoubtSince is not null)], ct);
        (Session Session, SessionService Service, ScheduledIep Iep)[] planned =
        [
            .. rows.Select(r => (
                r.Session, r.Service, new ScheduledIep(r.Service.IepId, r.StudentId, r.Status, IndividualPlan.LastSessionDayOf(r.EndDate, r.GraceDays)))),
        ];
        ILookup<Guid, (DateTimeOffset At, DateOnly From)> endMoves = await EndMovesAsync(
            [.. planned.Where(p => p.Session.PlannedDate > p.Iep.LastSessionDay).Select(p => p.Iep.Id).Distinct()], ct);
        var graceDays = rows.DistinctBy(r => r.Service.IepId).ToDictionary(r => r.Service.IepId, r => r.GraceDays);
        TimeZoneInfo zone = await dates.ZoneAsync(branchId, ct);
        return
        [
            .. from p in planned
               let causes = CausesOf(p.Session, p.Iep).ToArray()
               where causes.Length > 0
               orderby p.Session.Priority, p.Session.PlannedDate, byId[p.Iep.StudentId].FullNameAr, p.Session.Number, p.Session.Id
               select new SessionToReschedule(
                   p.Session, p.Service, p.Iep, byId[p.Iep.StudentId], causes, BranchDateReads.DateIn(zone, causes.Min(c => c.Since))),
        ];

        IEnumerable<ReschedulingCause> CausesOf(Session session, ScheduledIep iep)
        {
            DateOnly day = session.PlannedDate!.Value;
            if (days[day] is { DayOffId: not null } off)
            {
                yield return new ReschedulingCause(ReschedulingReason.DayOff, off.DayOffAddedAt, off.DayOffId, off.DayOffNameAr, off.DayOffNameEn);
            }

            if (absences[session.HolderId].FirstOrDefault(a => a.StartDate <= day && a.EndDate >= day) is { } absence)
            {
                // It can have come to them when they were marked already.
                yield return new ReschedulingCause(
                    ReschedulingReason.StaffAbsent, session.HolderInDoubtSince > absence.CreatedAt ? session.HolderInDoubtSince : absence.CreatedAt,
                    absence.Id);
            }

            if (day > iep.LastSessionDay)
            {
                // Since the last move away from an end date with which the day still held.
                yield return new ReschedulingCause(
                    ReschedulingReason.AfterEnd,
                    endMoves[iep.Id].Where(m => day <= IndividualPlan.LastSessionDayOf(m.From, graceDays[iep.Id])).Max(m => (DateTimeOffset?)m.At));
            }

            if (!withAccess[iep.StudentId].Contains(session.HolderId))
            {
                yield return new ReschedulingCause(ReschedulingReason.StaffLeft, session.HolderInDoubtSince);
            }

            if (tooLong.Contains(session.Id))
            {
                yield return new ReschedulingCause(ReschedulingReason.DayFull, session.HolderInDoubtSince);
            }
        }
    }

    /// <summary>How many Planned sessions stand on these days from today on, in the branch.</summary>
    /// <param name="teacherId">Only those that this person holds; null for all.</param>
    public async Task<int> CountOnAsync(Guid branchId, IReadOnlyCollection<DateOnly> days, Guid? teacherId, CancellationToken ct)
    {
        Guid[] inBranch = [.. await students.GetIdsInBranchAsync(branchId, ct)];
        DateOnly today = await dates.TodayInAsync(branchId, ct);
        IQueryable<Session> held = teacherId is { } teacher ? db.Sessions.Where(Session.HeldBy(teacher)) : db.Sessions;
        return await (
            from s in held
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            join i in db.Ieps on v.IepId equals i.Id
            where s.Status == SessionStatus.Planned && s.PlannedDate >= today && days.Contains(s.PlannedDate!.Value) && i.Status == IepStatus.Active
                && inBranch.Contains(i.StudentId)
            select s.Id).CountAsync(ct);
    }

    /// <summary>Those of these sessions with which a day is longer than the school day: that of who holds them, or of the Room.</summary>
    private async Task<IReadOnlySet<Guid>> TooLongAsync(Guid branchId, DateOnly today, Session[] inDoubt, CancellationToken ct)
    {
        if (inDoubt.Length == 0)
        {
            return new HashSet<Guid>();
        }

        (DateOnly from, DateOnly to) = (inDoubt.Min(s => s.PlannedDate!.Value), inDoubt.Max(s => s.PlannedDate!.Value));
        IReadOnlyList<ScheduledSession> standing = await scheduled.InAsync(branchId, from, to, ct);
        PlanningDays planning = await checks.OfAsync(branchId, today, await calendar.GetDaysAsync(branchId, from, to, ct), standing, [], ct);
        var ids = inDoubt.Select(s => s.Id).ToHashSet();
        return standing.Where(s => ids.Contains(s.Session.Id) && planning.IsTooLong(s.ToPlan(s.Day), s.Day, s.Session.RoomId)).Select(s => s.Session.Id).ToHashSet();
    }

    /// <summary>When the end date of these IEPs was moved, and from which day: by a Supervisor, or with a reopening.</summary>
    private async Task<ILookup<Guid, (DateTimeOffset At, DateOnly From)>> EndMovesAsync(Guid[] iepIds, CancellationToken ct)
    {
        List<IepHistoryEntry> lines = iepIds.Length == 0 ? []
            : await db.History.AsNoTracking()
                .Where(h => iepIds.Contains(h.IepId) && (h.Kind == IepHistoryKind.Reopened || h.Kind == IepHistoryKind.EndDateChanged)).ToListAsync(ct);
        return lines.SelectMany(h => h.ReadChanges(), (h, change) => (h.IepId, h.DoneAt, change)).Where(m => m.change.Field == "endDate")
            .ToLookup(m => m.IepId, m => (m.DoneAt, DateOnly.ParseExact(m.change.Before!.Value!, "yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }
}
