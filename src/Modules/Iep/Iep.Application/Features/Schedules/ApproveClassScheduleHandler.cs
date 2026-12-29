using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Schedules;

/// <summary>A place that does not hold any more, as the refusal of an approval names it.</summary>
internal sealed record PlaceProblem(Guid SessionId, Guid StudentId, DateOnly Day, string Code);

internal sealed class ApproveClassScheduleValidator : AbstractValidator<ApproveClassScheduleCommand>
{
    public ApproveClassScheduleValidator() => RuleFor(c => c.Week).NotNull().IsInTheCalendar();
}

/// <summary>Puts what the draft planned on the sessions, all of it or nothing.</summary>
internal sealed class ApproveClassScheduleHandler(
    IepDbContext db, BranchWeekReads branchWeeks, PlannedWeekReads weeks, ClassScheduleWrites schedules, ClassScheduleReads shown, IepReads ieps, TimeProvider clock)
    : ICommandHandler<ApproveClassScheduleCommand, ClassScheduleWeek>
{
    public async Task<Result<ClassScheduleWeek>> HandleAsync(ApproveClassScheduleCommand command, CancellationToken ct = default)
    {
        await schedules.LockAsync(command.BranchId, ct);

        // With the lock of the branch no place comes to the week any more, so these are all the students that it can be about.
        BranchWeek days = await branchWeeks.OfAsync(command.BranchId, command.Week!.Value, ct);
        IQueryable<SchedulePlace> placed = db.SchedulePlaces.Where(p => p.BranchId == command.BranchId && p.Day >= days.From && p.Day <= days.Last);
        await schedules.LockStudentsAsync(await placed.Select(p => p.SessionId).ToListAsync(ct), ct);
        PlannedWeek week = await weeks.OfAsync(command.BranchId, command.Week, ct);
        if (RefusalOf(week, command.ExpectedVersion) is { } refused)
        {
            return refused;
        }

        await PutInForceAsync([.. week.Sessions.Where(s => s.IsDraft)], week.Today, ct);

        // Also those that count nowhere any more: of an IEP that ended, or of a student who left the branch.
        db.SchedulePlaces.RemoveRange(await placed.ToListAsync(ct));
        ClassSchedule schedule = week.Schedule ?? ClassSchedule.Of(command.BranchId, week.Week.First, schedules.UserId, clock.GetUtcNow());
        if (week.Schedule is null)
        {
            db.ClassSchedules.Add(schedule);
        }

        DateTimeOffset now = clock.GetUtcNow();
        schedule.Approve(schedules.UserId, now);
        (Guid Teacher, int Sessions)[] teachers =
        [
            .. week.Sessions.Where(s => s.Session.IsPlanned).GroupBy(s => s.IsDraft ? s.Session.HolderOn(s.Day, s.Service) : s.Session.HolderId)
                .Select(g => (g.Key, g.Count())).OrderBy(t => t.Key),
        ];
        db.Outbox().Enqueue(new ClassScheduleApproved(
            Guid.CreateVersion7(), now, command.BranchId, week.Week.First, week.Week.Last, [.. teachers.Select(t => t.Teacher)],
            [.. teachers.Select(t => t.Sessions)], schedules.UserId));
        await db.SaveChangesAsync(ct);
        return await shown.WeekAsync(await weeks.OfAsync(command.BranchId, command.Week, ct), ct);
    }

    private static Error? RefusalOf(PlannedWeek week, uint? expectedVersion)
    {
        if (week.IsOver)
        {
            return IepErrors.ScheduleWeekOver;
        }

        if (week.Schedule is { IsApproved: true })
        {
            return IepErrors.ScheduleAlreadyApproved;
        }

        // Left out where there is a version is another one too: the caller saw a week without a place.
        if (week.Schedule?.Version != expectedVersion)
        {
            return ConcurrencyErrors.Conflict;
        }

        PlaceProblem[] problems =
        [
            .. week.Sessions.Select(s => (Of: s, Code: week.ProblemOf(s))).Where(s => s.Code is not null).OrderBy(s => s.Of.Day)
                .ThenBy(s => s.Of.Iep.StudentId).ThenBy(s => s.Of.Session.Number)
                .Select(s => new PlaceProblem(s.Of.Session.Id, s.Of.Iep.StudentId, s.Of.Day, s.Code!)),
        ];
        return problems.Length > 0 ? IepErrors.ScheduleHasProblems(problems) : null;
    }

    /// <summary>The places become the plans of their sessions, with one line in the history of each IEP.</summary>
    private async Task PutInForceAsync(ScheduledSession[] places, DateOnly today, CancellationToken ct)
    {
        Guid[] ids = [.. places.Select(p => p.Session.Id)];
        Dictionary<Guid, Session> sessions = await db.Sessions.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync(places.Select(p => p.Service.ProviderId), ct);
        foreach (IGrouping<Guid, ScheduledSession> ofIep in places.GroupBy(p => p.Iep.Id))
        {
            List<IepChange> days = [];
            foreach (ScheduledSession place in ofIep.OrderBy(p => p.Day).ThenBy(p => p.Service.ServiceNameEn, StringComparer.Ordinal).ThenBy(p => p.Session.Number))
            {
                Session session = sessions[place.Session.Id];
                session.PlanFor(place.Plan, place.Entry.Order, place.Service, today);
                if (place.GroupId is { } group)
                {
                    session.JoinGroup(group, today);
                }

                days.Add(ClassScheduleWrites.DayChangeOf(session, place.Service, null, names[place.Service.ProviderId]));
            }

            schedules.LogDays(ofIep.Key, days);
        }
    }
}
