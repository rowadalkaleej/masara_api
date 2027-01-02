using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Iep.Application.Features.Schedules;
using Iep.Contracts.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Rooms;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>A session of a group, with what the caller may do for its student.</summary>
internal sealed record GroupMember(Session Session, Guid IepId, StudentIepRights Rights)
{
    public bool IsRecordedByCaller => Rights.MayRecord(Session);
}

/// <summary>A group for who holds its sessions and for the Supervisors. Nobody else finds out that there is one.</summary>
internal sealed class SessionGroupReads(IepDbContext db, IepAccess access, SessionReads sessions, TimeProvider clock)
{
    /// <summary>Every session of it, also those that the caller may not record.</summary>
    public async Task<IReadOnlyList<GroupMember>> MembersAsync(Guid groupId, CancellationToken ct)
    {
        var found = await (
            from s in db.Sessions
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            where s.GroupId == groupId
            orderby s.Id
            select new { Session = s, v.IepId }).AsNoTracking().ToListAsync(ct);
        List<GroupMember> members = [];
        foreach (var member in found)
        {
            members.Add(new GroupMember(member.Session, member.IepId, await access.ToIepAsync(member.IepId, ct)));
        }

        return members;
    }

    /// <summary>The sessions of it that the caller may record; not found without any.</summary>
    public async Task<Result<SessionGroup>> OfAsync(Guid groupId, CancellationToken ct)
    {
        GroupMember[] mine = [.. (await MembersAsync(groupId, ct)).Where(m => m.IsRecordedByCaller)];
        if (mine.Length == 0)
        {
            return IepErrors.GroupNotFound;
        }

        Guid[] iepIds = [.. mine.Select(m => m.IepId)];
        Dictionary<Guid, IndividualPlan> ieps = await db.Ieps.AsNoTracking().Where(i => iepIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        Guid[] serviceIds = [.. mine.Select(m => m.Session.SessionServiceId)];
        Dictionary<Guid, SessionService> services = await db.SessionServices.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        Dictionary<Guid, ServiceView> views = [];
        foreach (GroupMember member in mine)
        {
            SessionService service = services[member.Session.SessionServiceId];
            views[service.Id] = (await sessions.ViewsAsync(ieps[member.IepId], [service], member.Rights, ct))[service.Id];
        }

        DateTimeOffset now = clock.GetUtcNow();
        Guid? roomId = mine[0].Session.RoomId;
        Room? room = roomId is null ? null : await db.Rooms.AsNoTracking().SingleAsync(r => r.Id == roomId, ct);
        IReadOnlyList<IepSession> items = await sessions.ItemsAsync([.. mine.Select(m => m.Session)], views, ct);
        return new SessionGroup(
            groupId, room is null ? null : new ClassScheduleRoom(room.Id, room.Name, room.IsActive),
            [
                .. mine.Zip(items).OrderBy(m => m.First.Rights.Student!.FullNameAr, PersonSort.Names).ThenBy(m => m.First.Session.Id)
                    .Select(m => new SessionOfGroup(
                        IepReads.StudentOf(m.First.Rights.Student!), m.First.IepId, m.Second, m.First.Session.RunningSince,
                        m.First.Session.IsLeftOpenTooLong(now))),
            ]);
    }
}

internal sealed class GetSessionGroupHandler(SessionGroupReads groups) : IQueryHandler<GetSessionGroupQuery, SessionGroup>
{
    public Task<Result<SessionGroup>> HandleAsync(GetSessionGroupQuery query, CancellationToken ct = default) => groups.OfAsync(query.GroupId, ct);
}

/// <summary>Each session starts by the steps of <see cref="StartSessionHandler"/>. Those of the group that were started before are left as they are.</summary>
internal sealed class StartSessionGroupHandler(
    IepDbContext db, SessionGroupReads groups, ClassScheduleWrites schedules, SessionEditWrites edits, SessionStartWrites starts)
    : ICommandHandler<StartSessionGroupCommand, SessionGroup>
{
    public async Task<Result<SessionGroup>> HandleAsync(StartSessionGroupCommand command, CancellationToken ct = default)
    {
        Guid[] locked = await db.Sessions.Where(s => s.GroupId == command.GroupId).Select(s => s.Id).ToArrayAsync(ct);
        await schedules.LockStudentsAsync(locked, ct);

        // With the locks of all its students a group neither grows nor shrinks.
        IReadOnlyList<GroupMember> members = await groups.MembersAsync(command.GroupId, ct);
        GroupMember[] planned = [.. members.Where(m => m.Session.IsPlanned)];
        if (!members.Any(m => m.IsRecordedByCaller))
        {
            return IepErrors.GroupNotFound;
        }

        if (planned.Any(m => !m.IsRecordedByCaller))
        {
            // Not which one: the caller does not read that student any more.
            return IepErrors.SessionNotYours;
        }

        if (members.Any(m => !locked.Contains(m.Session.Id)))
        {
            return ConcurrencyErrors.Conflict;
        }

        if (planned.Length == 0)
        {
            return IepErrors.SessionAlreadyStarted;
        }

        List<SessionToChange> found = [];
        foreach (GroupMember member in planned)
        {
            Result<SessionToChange> one = await edits.FindToRecordAsync(member.Session.Id, null, s => s.StartRefusal, ct);
            if (one.IsFailure)
            {
                return Named(one.Error, member);
            }

            found.Add(one.Value!);
        }

        return await starts.StartAsync(found, ct) is not var (refusal, sessionId) ? await groups.OfAsync(command.GroupId, ct)
            : planned.SingleOrDefault(m => m.Session.Id == sessionId) is { } reason ? Named(refusal, reason)
            : refusal;
    }

    private static Error Named(Error refusal, GroupMember member) =>
        refusal.WithExtension("sessionId", member.Session.Id).WithExtension("studentId", member.Rights.Student!.Id);
}
