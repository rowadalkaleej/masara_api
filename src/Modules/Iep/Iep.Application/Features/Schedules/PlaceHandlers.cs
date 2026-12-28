using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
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

internal static class PlaceHandlers
{
    /// <summary>For the checks of the next session of a service: it has no day, so who holds it does not go by one.</summary>
    /// <param name="service">With a next session.</param>
    public static Func<DateOnly, SessionToPlan> ToPlace(ServiceToPlan service) =>
        _ => new SessionToPlan(service.Next!.Id, service.Next.HolderId, service.Iep.StudentId, service.Next.Minutes, service.Iep.LastSessionDay);

    public static IRuleBuilderOptions<T, string?> IsAPriority<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(p => p is null || Enum.GetNames<SessionPriority>().Contains(p)).WithErrorCode(ValidationErrorCodes.Invalid);
}

/// <summary>The steps before a change of one session: the lock of the branch, then those of the students, and then everything that is decided on.</summary>
internal sealed class SchedulePlaceAccess(
    IepDbContext db, IepAccess access, PlannedWeekReads weeks, SessionRecordReads records, ClassScheduleWrites schedules, SessionGroupWrites groups)
{
    /// <summary>Whether the caller may plan for the student of this IEP in the branch. While they waited for the locks the student can have moved.</summary>
    /// <param name="iepId">The empty id when there is none.</param>
    public async Task<bool> LockAsync(Guid branchId, Guid iepId, CancellationToken ct)
    {
        await schedules.LockAsync(branchId, ct);
        StudentIepRights rights = await access.LockIepAsync(iepId, ct);
        return rights.Right == IepRight.Change && rights.Student!.BranchId == branchId;
    }

    /// <summary>A session that stands in a week of the branch and may change there. The students of its group are locked with its own.</summary>
    /// <param name="alsoStarted">A place is taken out also when its session was started or marked meanwhile.</param>
    /// <param name="joinedId">Another session whose group the change is about too; null for none.</param>
    public async Task<Result<(PlannedWeek Week, ScheduledSession Session)>> FindAsync(
        Guid branchId, Guid sessionId, uint? expectedVersion, bool alsoStarted, CancellationToken ct, Guid? joinedId = null)
    {
        await schedules.LockAsync(branchId, ct);
        await schedules.LockStudentsAsync(await groups.WithOthersAsync([sessionId, joinedId ?? sessionId], ct), ct);
        if (!await LockAsync(branchId, await records.IepOfAsync(sessionId, ct), ct))
        {
            return IepErrors.ScheduleSessionNotFound;
        }

        if (await ReadAsync(branchId, sessionId, ct) is not var (week, session))
        {
            return IepErrors.ScheduleSessionNotFound;
        }

        return week.IsOver ? IepErrors.ScheduleWeekOver
            : session.Session.PlanRefusal is { } notNow && !(alsoStarted && session.IsDraft) ? notNow
            : expectedVersion is { } expected && expected != session.Version ? ConcurrencyErrors.Conflict
            : (week, session);
    }

    /// <summary>The session with the week of the branch in which it stands; null when it stands in none.</summary>
    public async Task<(PlannedWeek Week, ScheduledSession Session)?> ReadAsync(Guid branchId, Guid sessionId, CancellationToken ct)
    {
        DateOnly? day = await db.Sessions.Where(s => s.Id == sessionId).Select(s => s.PlannedDate).SingleOrDefaultAsync(ct)
            ?? await db.SchedulePlaces.Where(p => p.SessionId == sessionId && p.BranchId == branchId).Select(p => (DateOnly?)p.Day).SingleOrDefaultAsync(ct)
            ?? await db.Sessions.Where(s => s.Id == sessionId).Select(s => s.HeldDate).SingleOrDefaultAsync(ct);
        if (day is null)
        {
            return null;
        }

        PlannedWeek week = await weeks.OfAsync(branchId, day, ct);
        return week.Find(sessionId) is { } session ? (week, session) : null;
    }
}

// ---- placing

internal sealed class PlaceNextSessionValidator : AbstractValidator<PlaceNextSessionCommand>
{
    public PlaceNextSessionValidator()
    {
        RuleFor(c => c.SessionServiceId).NotNull();
        RuleFor(c => c.Day).NotNull().IsInTheCalendar();
        RuleFor(c => c.Priority).IsAPriority();
    }
}

internal sealed class PlaceNextSessionHandler(
    IepDbContext db, SchedulePlaceAccess access, PlannedWeekReads weeks, ClassScheduleWrites schedules, SessionGroupWrites groups, ClassScheduleReads shown,
    TimeProvider clock)
    : ICommandHandler<PlaceNextSessionCommand, ClassScheduleEdit>
{
    public async Task<Result<ClassScheduleEdit>> HandleAsync(PlaceNextSessionCommand command, CancellationToken ct = default)
    {
        (Guid serviceId, DateOnly day) = (command.SessionServiceId!.Value, command.Day!.Value);
        Guid iepId = await db.SessionServices.Where(s => s.Id == serviceId).Select(s => s.IepId).SingleOrDefaultAsync(ct);
        if (!await access.LockAsync(command.BranchId, iepId, ct))
        {
            return IepErrors.ServiceNotFound;
        }

        PlannedWeek week = await weeks.OfAsync(command.BranchId, day, ct);
        if (week.IsOver)
        {
            return IepErrors.ScheduleWeekOver;
        }

        if (!week.Services.TryGetValue(serviceId, out ServiceToPlan? service))
        {
            // Only those of Active IEPs are there.
            return await db.Ieps.AnyAsync(i => i.Id == iepId && i.Status == IepStatus.Draft, ct) ? IepErrors.SessionsOnActiveOnly : IepErrors.IepNotOpen;
        }

        if (service.Next is not { } next)
        {
            return IepErrors.ScheduleNothingLeft;
        }

        if (week.Planning.RefusalOf(PlaceHandlers.ToPlace(service)(day), day, command.RoomId) is { } refused)
        {
            return refused;
        }

        SessionPlan plan = new(day, command.RoomId, command.Priority is { } priority ? Enum.Parse<SessionPriority>(priority) : SessionPriority.Normal);
        int order = week.NextOrder(next.HolderId, day);
        if (week.Schedule is { IsApproved: true })
        {
            Session session = await db.Sessions.SingleAsync(s => s.Id == next.Id, ct);
            await schedules.PlanAsync(new SessionToSchedule(session, service.Service, service.Iep.StudentId, command.BranchId), plan, order, ct);
        }
        else
        {
            schedules.DraftIn(week);
            await PutAsync(next.Id, command.BranchId, plan, order, ct);
        }

        await db.SaveChangesAsync(ct);
        return await shown.EditAsync(week, next.Id, null, ct);
    }

    /// <summary>It can have one that no longer counts: of a branch that the student has left, or of a week that is over.</summary>
    private async Task PutAsync(Guid sessionId, Guid branchId, SessionPlan plan, int order, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (await db.SchedulePlaces.SingleOrDefaultAsync(p => p.SessionId == sessionId, ct) is { } old)
        {
            old.PutAnew(branchId, plan, order, schedules.UserId, now);
            await groups.FollowAsync(ct);
        }
        else
        {
            db.SchedulePlaces.Add(SchedulePlace.Of(sessionId, branchId, plan, order, schedules.UserId, now));
        }
    }
}

// ---- changing

internal sealed class ChangePlaceValidator : AbstractValidator<ChangePlaceCommand>
{
    public ChangePlaceValidator()
    {
        RuleFor(c => c.Day).NotNull().IsInTheCalendar();
        RuleFor(c => c.Priority).NotNull().IsAPriority();
    }
}

/// <summary>What the draft placed stays a draft, and what is in force changes at once, whatever the state of the week. On another day the session leaves its
/// group. Another Room is that of the whole group.</summary>
internal sealed class ChangePlaceHandler(
    IepDbContext db, SchedulePlaceAccess access, ClassScheduleWrites schedules, SessionGroupWrites groups, ClassScheduleReads shown)
    : ICommandHandler<ChangePlaceCommand, ClassScheduleEdit>
{
    public async Task<Result<ClassScheduleEdit>> HandleAsync(ChangePlaceCommand command, CancellationToken ct = default)
    {
        Result<(PlannedWeek Week, ScheduledSession Session)> found = await access.FindAsync(
            command.BranchId, command.SessionId, command.ExpectedVersion, alsoStarted: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (PlannedWeek week, ScheduledSession session) = found.Value;
        DateOnly day = command.Day!.Value;
        if (!week.Week.Has(day))
        {
            return IepErrors.ScheduleDayInAnotherWeek;
        }

        SessionPlan plan = new(day, command.RoomId, Enum.Parse<SessionPriority>(command.Priority!));
        SessionToPlan wanted = session.ToPlan(day);
        if (week.Planning.RefusalOfMove(wanted, session.Plan, plan) is { } refused)
        {
            return refused;
        }

        IReadOnlyList<ScheduledSession> others = day == session.Day && plan.RoomId != session.Plan.RoomId ? week.TogetherWith(session) : [];
        if (others.Select(o => o.Session.PlanRefusal).FirstOrDefault(r => r is not null) is { } notAll)
        {
            return notAll;
        }

        if (plan != session.Plan)
        {
            // On another day it goes last. On the same one it keeps its number.
            await PutAsync(session, plan, day == session.Day ? session.Entry.Order : week.NextOrder(wanted.TeacherId, day), command.BranchId, ct);
            foreach (ScheduledSession other in others)
            {
                await PutAsync(other, other.Plan with { RoomId = plan.RoomId }, other.Entry.Order, command.BranchId, ct);
            }

            if (session.IsDraft)
            {
                await groups.FollowAsync(ct);
                schedules.DraftIn(week);
            }

            await db.SaveChangesAsync(ct);
        }

        return await shown.EditAsync(week, command.SessionId, StoodAt.Of(session), ct);
    }

    private async Task PutAsync(ScheduledSession of, SessionPlan plan, int? order, Guid branchId, CancellationToken ct)
    {
        Guid id = of.Session.Id;
        if (of.IsDraft)
        {
            (await db.SchedulePlaces.SingleAsync(p => p.SessionId == id, ct)).Put(plan, order!.Value);
        }
        else
        {
            await schedules.PlanAsync(
                new SessionToSchedule(await db.Sessions.SingleAsync(s => s.Id == id, ct), of.Service, of.Iep.StudentId, branchId), plan, order, ct);
        }
    }
}

// ---- taking out

internal sealed class RemovePlaceHandler(
    IepDbContext db, SchedulePlaceAccess access, ClassScheduleWrites schedules, SessionGroupWrites groups, ClassScheduleReads shown)
    : ICommandHandler<RemovePlaceCommand, ClassScheduleEdit>
{
    public async Task<Result<ClassScheduleEdit>> HandleAsync(RemovePlaceCommand command, CancellationToken ct = default)
    {
        Result<(PlannedWeek Week, ScheduledSession Session)> found = await access.FindAsync(
            command.BranchId, command.SessionId, command.ExpectedVersion, alsoStarted: true, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (PlannedWeek week, ScheduledSession session) = found.Value;
        if (session.IsDraft)
        {
            db.SchedulePlaces.Remove(await db.SchedulePlaces.SingleAsync(p => p.SessionId == command.SessionId, ct));
            await groups.FollowAsync(ct);
            schedules.DraftIn(week);
        }
        else
        {
            await schedules.PlanAsync(
                new SessionToSchedule(await db.Sessions.SingleAsync(s => s.Id == command.SessionId, ct), session.Service, session.Iep.StudentId, command.BranchId),
                new SessionPlan(null, null, session.Plan.Priority), null, ct);
        }

        await db.SaveChangesAsync(ct);
        return await shown.EditAsync(week, command.SessionId, StoodAt.Of(session), ct);
    }
}

// ---- the order of a day

internal sealed class SetDayOrderValidator : AbstractValidator<SetDayOrderCommand>
{
    public SetDayOrderValidator()
    {
        RuleFor(c => c.TeacherId).NotNull();
        RuleFor(c => c.Day).NotNull().IsInTheCalendar();
        RuleFor(c => c.SessionIds).NotEmpty().Must(ids => ids is null || ids.Distinct().Count() == ids.Count).WithErrorCode(ValidationErrorCodes.Invalid);
    }
}

internal sealed class SetDayOrderHandler(
    IepDbContext db, PlannedWeekReads weeks, ClassScheduleWrites schedules, ClassScheduleReads shown) : ICommandHandler<SetDayOrderCommand, ClassScheduleEdit>
{
    public async Task<Result<ClassScheduleEdit>> HandleAsync(SetDayOrderCommand command, CancellationToken ct = default)
    {
        (Guid teacherId, DateOnly day, IReadOnlyList<Guid> asked) = (command.TeacherId!.Value, command.Day!.Value, command.SessionIds!);
        await schedules.LockAsync(command.BranchId, ct);
        await schedules.LockStudentsAsync(asked, ct);
        PlannedWeek week = await weeks.OfAsync(command.BranchId, day, ct);
        if (week.IsOver)
        {
            return IepErrors.ScheduleWeekOver;
        }

        if (day < week.Today)
        {
            return IepErrors.SessionDayPast;
        }

        // When these are the same, the student of each is locked.
        IReadOnlyList<ScheduledSession> list = week.DayOf(teacherId, day);
        if (!list.Select(s => s.Session.Id).ToHashSet().SetEquals(asked))
        {
            return IepErrors.ScheduleOrderOutdated;
        }

        IReadOnlyDictionary<Guid, int> orders = DayList.Reorder([.. list.Select(s => s.Entry)], asked);
        if (orders.Count > 0)
        {
            Guid[] ids = [.. orders.Keys];
            Dictionary<Guid, SchedulePlace> places = await db.SchedulePlaces.Where(p => ids.Contains(p.SessionId)).ToDictionaryAsync(p => p.SessionId, ct);
            Dictionary<Guid, Session> sessions = await db.Sessions.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
            foreach (ScheduledSession of in list.Where(s => orders.ContainsKey(s.Session.Id)))
            {
                Guid id = of.Session.Id;
                if (of.IsDraft)
                {
                    places[id].SetDayOrder(orders[id]);
                }
                else
                {
                    sessions[id].SetDayOrder(orders[id]);
                }
            }

            if (week.Schedule is { } schedule)
            {
                schedules.Touch(schedule);
                if (schedule.IsApproved)
                {
                    schedules.LogOrder(schedule, teacherId, day);
                }
            }

            await db.SaveChangesAsync(ct);
        }

        return await shown.EditAsync(week, null, new StoodAt(day, teacherId, Guid.Empty, null), ct);
    }
}
