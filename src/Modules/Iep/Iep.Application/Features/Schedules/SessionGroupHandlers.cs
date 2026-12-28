using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

// The sessions that one teacher runs together, as the Class Schedule makes and undoes them (glossary: Group session).

/// <summary>Only what can really come is offered.</summary>
internal sealed class GetGroupChoiceHandler(SchedulePlaceAccess access, IStudentDirectory students, IepDbContext db)
    : IQueryHandler<GetGroupChoiceQuery, ClassScheduleGroupChoice>
{
    public async Task<Result<ClassScheduleGroupChoice>> HandleAsync(GetGroupChoiceQuery query, CancellationToken ct = default)
    {
        if (await access.ReadAsync(query.BranchId, query.SessionId, ct) is not var (week, session))
        {
            return IepErrors.ScheduleSessionNotFound;
        }

        IReadOnlyList<ScheduledSession> members = week.TogetherWith(session);
        ScheduledSession[] offered = week.IsOver ? []
            : [.. week.DayOf(session.Session.HolderId, session.Day).Where(s => !session.Together.Contains(s.Session.Id) && week.RefusalOfJoining(s, session) is null)];
        ScheduledSession[] shown = [.. members, .. offered];
        var names = (await students.GetAsync(shown.Select(s => s.Iep.StudentId).Distinct(), ct)).ToDictionary(s => s.Id);
        Guid[] roomIds = [.. shown.Select(s => s.Plan.RoomId).OfType<Guid>().Distinct()];
        Dictionary<Guid, ClassScheduleRoom> rooms = await db.Rooms.Where(r => roomIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => new ClassScheduleRoom(r.Id, r.Name, r.IsActive), ct);
        return new ClassScheduleGroupChoice(session.GroupId, InOrder(members), InOrder(offered));

        ClassScheduleGroupSession[] InOrder(IEnumerable<ScheduledSession> sessions) =>
        [
            .. sessions.OrderBy(s => names[s.Iep.StudentId].FullNameAr, StringComparer.Ordinal).ThenBy(s => s.Iep.StudentId).ThenBy(s => s.Session.Number)
                .Select(s => new ClassScheduleGroupSession(
                    s.Session.Id, IepReads.StudentOf(names[s.Iep.StudentId]), IepReads.Entry(s.Service.Entry), s.Session.Number, s.Session.Minutes,
                    s.Plan.RoomId is { } room ? rooms[room] : null, s.GroupId, s.Version)),
        ];
    }
}

internal sealed class JoinGroupValidator : AbstractValidator<JoinGroupCommand>
{
    public JoinGroupValidator() => RuleFor(c => c.WithSessionId).NotNull();
}

/// <summary>Everything about the other session is read after the locks, so only the version of the one that comes is asked for.</summary>
internal sealed class JoinGroupHandler(
    IepDbContext db, SchedulePlaceAccess access, ClassScheduleWrites schedules, SessionGroupWrites groups, ClassScheduleReads shown)
    : ICommandHandler<JoinGroupCommand, ClassScheduleEdit>
{
    public async Task<Result<ClassScheduleEdit>> HandleAsync(JoinGroupCommand command, CancellationToken ct = default)
    {
        Result<(PlannedWeek Week, ScheduledSession Session)> found = await access.FindAsync(
            command.BranchId, command.SessionId, command.ExpectedVersion, alsoStarted: false, ct, command.WithSessionId);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (PlannedWeek week, ScheduledSession session) = found.Value;
        if (week.Find(command.WithSessionId!.Value) is not { } with)
        {
            return IepErrors.ScheduleSessionNotFound;
        }

        if (!session.Together.Contains(with.Session.Id))
        {
            if (week.RefusalOfJoining(session, with) is { } refused)
            {
                return refused;
            }

            await JoinAsync(week, with.GroupId is null ? [session, with] : [session], with.GroupId ?? Guid.CreateVersion7(), with.Plan.RoomId, ct);
            await db.SaveChangesAsync(ct);
        }

        return await shown.EditAsync(week, command.SessionId, StoodAt.Of(session), ct);
    }

    private async Task JoinAsync(PlannedWeek week, ScheduledSession[] joining, Guid groupId, Guid? roomId, CancellationToken ct)
    {
        Guid[] ids = [.. joining.Select(j => j.Session.Id)];
        if (joining[0].IsDraft)
        {
            foreach (SchedulePlace place in await db.SchedulePlaces.Where(p => ids.Contains(p.SessionId)).ToListAsync(ct))
            {
                place.Put(place.Plan with { RoomId = roomId }, place.DayOrder);
                place.JoinGroup(groupId);
            }

            await groups.FollowAsync(ct);
            schedules.DraftIn(week);
            return;
        }

        Dictionary<Guid, Session> sessions = await db.Sessions.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        await schedules.GroupAsync(
            [.. joining.Select(j => new SessionToSchedule(sessions[j.Session.Id], j.Service, j.Iep.StudentId, week.Week.BranchId))], groupId, roomId, ct);
    }
}

/// <summary>Never refused because the day is longer then: the session keeps what it has. In a draft the approval says so.</summary>
internal sealed class LeaveGroupHandler(
    IepDbContext db, SchedulePlaceAccess access, ClassScheduleWrites schedules, SessionGroupWrites groups, ClassScheduleReads shown)
    : ICommandHandler<LeaveGroupCommand, ClassScheduleEdit>
{
    public async Task<Result<ClassScheduleEdit>> HandleAsync(LeaveGroupCommand command, CancellationToken ct = default)
    {
        Result<(PlannedWeek Week, ScheduledSession Session)> found = await access.FindAsync(
            command.BranchId, command.SessionId, command.ExpectedVersion, alsoStarted: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (PlannedWeek week, ScheduledSession session) = found.Value;
        if (session.GroupId is not null)
        {
            if (session.Day < week.Today)
            {
                return IepErrors.SessionDayPast;
            }

            if (session.IsDraft)
            {
                (await db.SchedulePlaces.SingleAsync(p => p.SessionId == command.SessionId, ct)).LeaveGroup();
                await groups.FollowAsync(ct);
                schedules.DraftIn(week);
            }
            else
            {
                await schedules.UngroupAsync(
                    new SessionToSchedule(
                        await db.Sessions.SingleAsync(s => s.Id == command.SessionId, ct), session.Service, session.Iep.StudentId, command.BranchId), ct);
            }

            await db.SaveChangesAsync(ct);
        }

        return await shown.EditAsync(week, command.SessionId, StoodAt.Of(session), ct);
    }
}
