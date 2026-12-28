using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>What copying and filling have in common: they plan a whole week in which nothing stands yet.</summary>
internal sealed class EmptyWeekWrites(
    IepDbContext db, IStudentDirectory students, PlannedWeekReads weeks, ClassScheduleWrites schedules, ClassScheduleReads shown, TimeProvider clock)
{
    /// <summary>The week, read after the lock of the branch and those of its students with an Active IEP. A week that is not empty is refused.</summary>
    public async Task<Result<PlannedWeek>> ReadAsync(Guid branchId, DateOnly day, CancellationToken ct)
    {
        await schedules.LockAsync(branchId, ct);
        Guid[] inBranch = [.. await students.GetIdsInBranchAsync(branchId, ct)];
        List<Guid> locked = await db.Ieps.Where(i => i.Status == IepStatus.Active && inBranch.Contains(i.StudentId)).Select(i => i.StudentId).Distinct().ToListAsync(ct);
        await db.Database.LockManyAsync(IepLocks.Student, locked, ct);
        PlannedWeek week = await weeks.OfAsync(branchId, day, ct);
        if (week.IsOver)
        {
            return IepErrors.ScheduleWeekOver;
        }

        if (week.Sessions.Count > 0 || week.Schedule is { IsApproved: true })
        {
            return IepErrors.ScheduleNotEmpty;
        }

        // Who came to the branch or got an Active IEP meanwhile is not locked. Theirs stay to place.
        return week with { Services = week.Services.Where(s => locked.Contains(s.Value.Iep.StudentId)).ToDictionary() };
    }

    /// <summary>Saves the places of the week as its draft, also when there are none.</summary>
    /// <param name="before">As <see cref="ReadAsync"/> gave it.</param>
    /// <param name="planned">The same week with its places.</param>
    public async Task<ClassSchedulePlanned> SaveAsync(PlannedWeek before, PlannedWeek planned, CancellationToken ct)
    {
        Guid branchId = before.Week.BranchId;
        DateTimeOffset now = clock.GetUtcNow();
        Guid[] ids = [.. planned.Sessions.Select(s => s.Session.Id)];

        // A session can have a place that no longer counts: of a branch that the student has left, or of a week that is over.
        Dictionary<Guid, SchedulePlace> old = await db.SchedulePlaces.Where(p => ids.Contains(p.SessionId)).ToDictionaryAsync(p => p.SessionId, ct);
        foreach (ScheduledSession session in planned.Sessions)
        {
            (SessionPlan plan, int order) = (session.Plan, session.Entry.Order!.Value);
            SchedulePlace? place = old.GetValueOrDefault(session.Session.Id);
            place?.PutAnew(branchId, plan, order, schedules.UserId, now);
            place ??= SchedulePlace.Of(session.Session.Id, branchId, plan, order, schedules.UserId, now);
            if (session.GroupId is { } group)
            {
                place.JoinGroup(group);
            }

            if (!old.ContainsKey(session.Session.Id))
            {
                db.SchedulePlaces.Add(place);
            }
        }

        await schedules.FollowDraftAsync(before, ct);
        await db.SaveChangesAsync(ct);
        PlannedWeek after = await weeks.OfAsync(branchId, before.Week.First, ct);
        return new ClassSchedulePlanned(await shown.WeekAsync(after, ct), ids.Length, after.Services.Values.Sum(after.LeftOf));
    }
}

// ---- copying the week before

internal sealed class CopyPreviousWeekValidator : AbstractValidator<CopyPreviousWeekCommand>
{
    public CopyPreviousWeekValidator() => RuleFor(c => c.Week).NotNull().IsInTheCalendar();
}

internal sealed class CopyPreviousWeekHandler(EmptyWeekWrites weeks) : ICommandHandler<CopyPreviousWeekCommand, ClassSchedulePlanned>
{
    public async Task<Result<ClassSchedulePlanned>> HandleAsync(CopyPreviousWeekCommand command, CancellationToken ct = default)
    {
        Result<PlannedWeek> found = await weeks.ReadAsync(command.BranchId, command.Week!.Value, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        PlannedWeek week = found.Value!;
        return week.CanCopy ? await weeks.SaveAsync(week, WeekPlanner.Copy(week), ct) : IepErrors.ScheduleNothingToCopy;
    }
}

// ---- filling with suggested days

internal sealed class FillClassScheduleValidator : AbstractValidator<FillClassScheduleCommand>
{
    public FillClassScheduleValidator() => RuleFor(c => c.Week).NotNull().IsInTheCalendar();
}

internal sealed class FillClassScheduleHandler(EmptyWeekWrites weeks) : ICommandHandler<FillClassScheduleCommand, ClassSchedulePlanned>
{
    public async Task<Result<ClassSchedulePlanned>> HandleAsync(FillClassScheduleCommand command, CancellationToken ct = default)
    {
        Result<PlannedWeek> found = await weeks.ReadAsync(command.BranchId, command.Week!.Value, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        PlannedWeek week = found.Value!;
        return week.CanCopy ? IepErrors.ScheduleCanCopy : await weeks.SaveAsync(week, WeekPlanner.Fill(week), ct);
    }
}
