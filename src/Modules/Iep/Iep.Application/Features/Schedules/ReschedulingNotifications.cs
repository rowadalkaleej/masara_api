using System.Globalization;
using BuildingBlocks.Events;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Education.Contracts;
using Education.Contracts.Calendar;
using Identity.Contracts.Users;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Absences;
using Iep.Contracts.Schedules;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>Tells the Supervisors of a branch how many sessions need a decision because of new time off. They find these in the list of what needs rescheduling.
/// Once none of them needs one any more, it is handled (<see cref="TimeOffHandledJob"/>).</summary>
internal sealed class ReschedulingMessageWrites(IUserDirectory users, INotificationSender sender)
{
    /// <summary>The Class Schedule with the first of the sessions that need rescheduling.</summary>
    public const string Link = "/iep/class-schedule?reschedule=true";

    /// <param name="except">Who added the time off.</param>
    /// <param name="subjectId">The time off.</param>
    /// <param name="who">What the text names beside the days and the number.</param>
    public async Task ToSupervisorsAsync(
        Guid branchId, string key, Guid? except, Guid subjectId, DateOnly from, DateOnly to, int sessions, IReadOnlyDictionary<string, string> who,
        CancellationToken ct) =>
        await sender.SendInAppAsync(
            [.. (await users.GetSupervisorsOfBranchAsync(branchId, ct)).Where(u => u != except)], key,
            new Dictionary<string, string>(who)
            {
                ["from"] = ClassScheduleLinks.TextOf(from), ["to"] = ClassScheduleLinks.TextOf(to), ["count"] = sessions.ToString(CultureInfo.InvariantCulture),
            },
            null, Link, subjectId, ct: ct);
}

/// <summary>The days from start to end that a Day off got at one moment.</summary>
/// <param name="At">Of the days that are off only since later, as after another change, the message of that one tells.</param>
/// <param name="Before">The days that it had before, of which somebody was told then.</param>
internal sealed record NewDaysOff(Guid BranchId, Guid DayOffId, DateOnly From, DateOnly To, DateTimeOffset At, Guid? By, (DateOnly From, DateOnly To)? Before = null)
{
    public bool Has(BranchCalendarDay day) =>
        day.DayOffId == DayOffId && day.DayOffSince <= At && !(Before is { } before && before.From <= day.Date && day.Date <= before.To);
}

/// <summary>Nobody is told when no session stands on the days, nor when the Day off was removed by now. With the lock of the branch, whatever was being placed on
/// these days is there.</summary>
internal sealed class DayOffMessageWrites(
    ReschedulingReads sessions, ClassScheduleWrites schedules, IBranchCalendar calendar, ReschedulingMessageWrites messages)
{
    /// <summary>One message for each stretch of days, with the sessions on it: days between two stretches were off already, or are not.</summary>
    public async Task OfAsync(NewDaysOff days, CancellationToken ct)
    {
        await schedules.LockAsync(days.BranchId, ct);
        BranchCalendarDay[] off = [.. (await calendar.GetDaysAsync(days.BranchId, days.From, days.To, ct)).Where(days.Has)];
        foreach (BranchCalendarDay[] stretch in off.Index().GroupBy(d => d.Item.Date.DayNumber - d.Index, d => d.Item).Select(g => g.ToArray()))
        {
            int waiting = await sessions.CountOnAsync(days.BranchId, [.. stretch.Select(d => d.Date)], null, ct);
            if (waiting > 0)
            {
                await messages.ToSupervisorsAsync(
                    days.BranchId, NotificationTemplateKeys.IepDayOffSessions, days.By, days.DayOffId, stretch[0].Date, stretch[^1].Date, waiting,
                    new Dictionary<string, string> { ["nameAr"] = stretch[0].DayOffNameAr!, ["nameEn"] = stretch[0].DayOffNameEn! }, ct);
            }
        }
    }
}

internal sealed class DayOffAddedNotification(DayOffMessageWrites messages) : IIntegrationEventHandler<DayOffAdded>
{
    public Task HandleAsync(DayOffAdded e, CancellationToken ct) =>
        messages.OfAsync(new(e.BranchId, e.DayOffId, e.StartDate, e.EndDate, e.OccurredAtUtc, e.By), ct);
}

internal sealed class DayOffDatesChangedNotification(DayOffMessageWrites messages) : IIntegrationEventHandler<DayOffDatesChanged>
{
    public Task HandleAsync(DayOffDatesChanged e, CancellationToken ct) =>
        messages.OfAsync(new(e.BranchId, e.DayOffId, e.StartDate, e.EndDate, e.OccurredAtUtc, e.By, (e.StartDateBefore, e.EndDateBefore)), ct);
}

/// <summary>The same for an absence.</summary>
internal sealed class TeacherMarkedAbsentNotification(
    IepDbContext db, ReschedulingReads sessions, ClassScheduleWrites schedules, IUserDirectory users, ReschedulingMessageWrites messages)
    : IIntegrationEventHandler<TeacherMarkedAbsent>
{
    public async Task HandleAsync(TeacherMarkedAbsent e, CancellationToken ct)
    {
        await schedules.LockAsync(e.BranchId, ct);
        if (!await db.TeacherAbsences.AnyAsync(a => a.Id == e.AbsenceId, ct))
        {
            return;
        }

        DateOnly[] days = [.. Enumerable.Range(0, e.EndDate.DayNumber - e.StartDate.DayNumber + 1).Select(e.StartDate.AddDays)];
        int waiting = await sessions.CountOnAsync(e.BranchId, days, e.TeacherId, ct);
        if (waiting > 0 && await users.GetAsync(e.TeacherId, ct) is { } teacher)
        {
            await messages.ToSupervisorsAsync(
                e.BranchId, NotificationTemplateKeys.IepAbsenceSessions, e.By, e.AbsenceId, e.StartDate, e.EndDate, waiting,
                new Dictionary<string, string> { ["teacherAr"] = teacher.FullName, ["teacherEn"] = teacher.FullNameEn ?? teacher.FullName }, ct);
        }
    }
}

/// <summary>Who left the care team keeps their open sessions until a Supervisor gives these to somebody else. When they were a provider, the Supervisors are asked
/// for another one. Not when they are back by now.</summary>
internal sealed class SessionsLeftToReassignNotification(
    IepDbContext db, IStudentDirectory students, ICareTeamDirectory careTeams, OpenSessionWrites openSessions, BranchDateReads dates, IepWorkWrites work,
    IepMessageWrites messages) : IIntegrationEventHandler<CareTeamMemberLeft>
{
    public async Task HandleAsync(CareTeamMemberLeft e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if ((await careTeams.GetMembersAsync([e.StudentId], ct)).Any(m => m.UserId == e.UserId))
        {
            return;
        }

        StudentSummary student = (await students.GetAsync([e.StudentId], ct)).Single();
        await openSessions.LeaveCareTeamAsync(student, e.UserId, ct);
        DateOnly today = await dates.TodayAsync(student, ct);
        List<SessionService> given = await db.SessionServices.AsNoTracking()
            .Where(v => v.ProviderId == e.UserId && db.Ieps.Any(i => i.Id == v.IepId && i.StudentId == e.StudentId && i.Status == IepStatus.Active)).ToListAsync(ct);
        if (given.Find(v => !v.HasEnded(today)) is { } service)
        {
            await messages.ToSupervisorsAsync(e.StudentId, service.IepId, NotificationTemplateKeys.IepSessionsToReassign, e.By, ct);
        }
    }
}

/// <summary>Tells the guardians in the app that their child's week changed. Not while a Supervisor does not show them the sessions of the IEP, and not of sessions that
/// need rescheduling now: they are told of the decision.</summary>
internal sealed class StudentWeekChangedNotification(IepDbContext db, IStudentDirectory students, ReschedulingReads rescheduling, IepMessageWrites messages)
    : IIntegrationEventHandler<StudentWeekChanged>
{
    public async Task HandleAsync(StudentWeekChanged e, CancellationToken ct)
    {
        if (await db.Ieps.AsNoTracking().SingleOrDefaultAsync(i => i.StudentId == e.StudentId && i.Status == IepStatus.Active, ct) is not { } iep
            || !GuardianPart.ShowsSessions(iep))
        {
            return;
        }

        if (e.IsGone)
        {
            await messages.OfDayWithoutSessionAsync(e.StudentId, e.Day, e.By, ct);
            return;
        }

        StudentSummary student = (await students.GetAsync([e.StudentId], ct)).Single();
        IReadOnlySet<Guid> waiting = await rescheduling.WaitingAsync(student.BranchId, e.SessionIds, ct);
        if (e.SessionIds.Any(s => !waiting.Contains(s)))
        {
            await messages.OfWeekAsync(e.StudentId, e.Day, e.By, ct);
        }
    }
}
