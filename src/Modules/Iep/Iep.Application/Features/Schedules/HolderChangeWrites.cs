using Education.Contracts;
using Iep.Application.Features.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>Another person holds sessions that have a day: the service got another provider, or a Supervisor set or took off a substitute. The sessions keep their
/// day and their Room. Whoever calls it took the lock of the branch and that of the student, and saves.</summary>
internal sealed class HolderChangeWrites(
    IepDbContext db, ScheduledSessionReads scheduled, PlanningChecks checks, IBranchCalendar calendar, BranchDateReads dates, ClassScheduleWrites schedules,
    TimeProvider clock)
{
    /// <summary>Who holds each Planned session of the service that has a day from today on, before the service gets another provider.</summary>
    public async Task<IReadOnlyList<(Session Session, Guid HolderId)>> HoldersAsync(StudentSummary student, Guid serviceId, CancellationToken ct)
    {
        DateOnly today = await dates.TodayAsync(student, ct);
        return
        [
            .. (await db.Sessions.Where(s => s.SessionServiceId == serviceId && s.Status == SessionStatus.Planned && s.PlannedDate >= today).ToListAsync(ct))
                .Select(s => (s, s.HolderId)),
        ];
    }

    /// <summary>Why this person cannot stand in on the day that the session has; null when they can, when it has none, and when its day has passed.</summary>
    public async Task<Error?> RefusalAsync(StudentSummary student, Session session, Guid userId, CancellationToken ct)
    {
        DateOnly today = await dates.TodayAsync(student, ct);
        if (session.PlannedDate is not { } day || day < today)
        {
            return null;
        }

        PlanningDays planning = await checks.OfAsync(
            student.BranchId, today, await calendar.GetDaysAsync(student.BranchId, day, day, ct), await scheduled.InAsync(student.BranchId, day, day, ct),
            [userId], ct);
        return planning.RefusalOfHolder(new SessionToPlan(session.Id, userId, student.Id, session.Minutes, null), day);
    }

    /// <summary>After the change, and before it is saved. A session stays where the day of who holds it now has room for it, the more important ones first. Where it
    /// has none, or they are absent, a Supervisor has to decide (<see cref="ReschedulingReads"/>). The approved weeks have the change in their log.</summary>
    /// <param name="service">Only to read.</param>
    /// <param name="before">With who held each before. What did not change is passed over.</param>
    public async Task FollowAsync(
        StudentSummary student, SessionService service, IReadOnlyList<(Session Session, Guid HolderId)> before, CancellationToken ct)
    {
        (Session Session, Guid HolderId)[] changed = [.. before.Where(b => b.Session.PlannedDate is not null && b.Session.HolderId != b.HolderId)];
        if (changed.Length == 0)
        {
            return;
        }

        DateOnly today = await dates.TodayAsync(student, ct);
        Session[] toCome =
        [
            .. changed.Select(c => c.Session).Where(s => s.PlannedDate >= today).OrderBy(s => s.PlannedDate).ThenBy(s => s.Priority).ThenBy(s => s.Number),
        ];
        if (toCome.Length > 0)
        {
            (DateOnly from, DateOnly to) = (toCome[0].PlannedDate!.Value, toCome[^1].PlannedDate!.Value);
            var ids = toCome.Select(s => s.Id).ToHashSet();
            PlanningDays planning = await checks.OfAsync(
                student.BranchId, today, await calendar.GetDaysAsync(student.BranchId, from, to, ct),
                (await scheduled.InAsync(student.BranchId, from, to, ct)).Where(s => !ids.Contains(s.Session.Id)), toCome.Select(s => s.HolderId), ct);
            foreach (Session session in toCome)
            {
                DateOnly day = session.PlannedDate!.Value;
                SessionToPlan wanted = new(session.Id, session.HolderId, student.Id, session.Minutes, null);
                if (planning.IsAbsent(session.HolderId, day) || planning.IsTooLong(wanted, day, session.RoomId))
                {
                    session.DoubtHolder(clock.GetUtcNow());
                }
                else
                {
                    planning = planning.With([new DayMinutes(session.Id, day, session.HolderId, student.Id, session.RoomId, session.Minutes)]);
                }
            }
        }

        await schedules.LogHoldersAsync([.. changed.Select(c => (new SessionToSchedule(c.Session, service, student.Id, student.BranchId), c.HolderId))], ct);
    }
}
