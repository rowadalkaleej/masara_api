using BuildingBlocks.Persistence;
using Iep.Application.Features.Schedules;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>The one place for what is left of a group (glossary: Group session). The domain takes a session out of its group. Here its place in a draft Class
/// Schedule follows, and the last one of a group is in none any more. That one is of another student, whose lock the caller need not have: the lock of the group
/// sees to it that of two who leave at once the second finds what the first left. Whoever calls it has the locks of the students that they change, and
/// saves.</summary>
internal sealed class SessionGroupWrites(IepDbContext db, IStudentDirectory students, BranchDateReads dates)
{
    /// <summary>These sessions with all that are in a group with one of them, here or by a draft. With the lock of a branch nobody comes to a group in it, so
    /// after that these are all that a change of the group can be about.</summary>
    public async Task<IReadOnlyList<Guid>> WithOthersAsync(IReadOnlyCollection<Guid> sessionIds, CancellationToken ct)
    {
        Guid[] groups = await db.Sessions.Where(s => s.GroupId != null && sessionIds.Contains(s.Id)).Select(s => s.GroupId!.Value)
            .Concat(db.SchedulePlaces.Where(p => p.GroupId != null && sessionIds.Contains(p.SessionId)).Select(p => p.GroupId!.Value)).ToArrayAsync(ct);
        return groups.Length == 0 ? [.. sessionIds] :
        [
            .. sessionIds.Union(await db.Sessions.Where(s => s.GroupId != null && groups.Contains(s.GroupId.Value)).Select(s => s.Id)
                .Concat(db.SchedulePlaces.Where(p => p.GroupId != null && groups.Contains(p.GroupId.Value)).Select(p => p.SessionId)).ToListAsync(ct)),
        ];
    }

    /// <summary>This session with those that are in its former group, or were. With the lock of the branch nobody comes to a group in it.</summary>
    public async Task<IReadOnlyList<Guid>> WithFormerOthersAsync(Guid sessionId, CancellationToken ct) => await db.Sessions
        .Where(s => s.Id == sessionId || db.Sessions.Any(o => o.Id == sessionId && o.FormerGroupId != null
            && (s.GroupId == o.FormerGroupId || s.FormerGroupId == o.FormerGroupId))).Select(s => s.Id).ToListAsync(ct);

    /// <summary>After every change that can take a session or a place out of a group, and before it is saved.</summary>
    /// <param name="branchId">Where the group is.</param>
    /// <returns>The sessions in force that were the last ones of their group.</returns>
    public async Task<IReadOnlyList<Session>> FollowAsync(Guid branchId, CancellationToken ct)
    {
        EntityEntry<Session>[] left = [.. db.ChangeTracker.Entries<Session>().Where(e => e.State == EntityState.Deleted || e.Entity.LeavesAnyGroup)];
        Guid[] removed = [.. left.Where(e => e.State == EntityState.Deleted).Select(e => e.Entity.Id)];
        Guid[] staying = [.. left.Select(e => e.Entity.Id).Except(removed)];
        if (staying.Length > 0)
        {
            foreach (SchedulePlace place in await db.SchedulePlaces.Where(p => p.GroupId != null && staying.Contains(p.SessionId)).ToListAsync(ct))
            {
                place.LeaveGroup();
            }
        }

        // The place of a session that is removed goes along with it in the database.
        Guid[] ofRemoved = removed.Length == 0 ? []
            : await db.SchedulePlaces.Where(p => p.GroupId != null && removed.Contains(p.SessionId)).Select(p => p.GroupId!.Value).ToArrayAsync(ct);
        EntityEntry<SchedulePlace>[] places = [.. db.ChangeTracker.Entries<SchedulePlace>().Where(e => IsOut(e, e.Property(p => p.GroupId)))];
        return await DissolveAsync(
            [
                .. left.Where(e => IsOut(e, e.Property(s => s.GroupId))).Select(e => e.Property(s => s.GroupId).OriginalValue!.Value),
                .. places.Select(e => e.Property(p => p.GroupId).OriginalValue!.Value), .. ofRemoved,
            ],
            [.. left.Select(e => e.Entity.Id), .. places.Select(e => e.Entity.SessionId)], branchId, ct);

        static bool IsOut(EntityEntry entry, PropertyEntry group) =>
            group.OriginalValue is not null && (entry.State == EntityState.Deleted || !Equals(group.OriginalValue, group.CurrentValue));
    }

    /// <summary>The student has left the branch, and all their sessions leave their groups, whatever became of them. The others of a group stay behind.</summary>
    /// <param name="branchId">The one they left.</param>
    public Task LeaveBranchAsync(Guid studentId, Guid branchId, CancellationToken ct) => LeaveAllAsync(
        db.Sessions.Where(s => db.SessionServices.Any(v => v.Id == s.SessionServiceId && db.Ieps.Any(i => i.Id == v.IepId && i.StudentId == studentId))), branchId, ct);

    /// <summary>For a session that was open when its student left the branch: it leaves its group once it is closed, before that is saved.
    /// So does one that the others left meanwhile.</summary>
    /// <param name="branchId">Where its student is now.</param>
    public async Task LeaveOthersElsewhereAsync(Session session, Guid branchId, CancellationToken ct)
    {
        if (session.GroupId is not { } groupId || session.RunningSince is not null)
        {
            return;
        }

        List<Guid> others = await (
            from s in db.Sessions
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            join i in db.Ieps on v.IepId equals i.Id
            where s.GroupId == groupId && s.Id != session.Id
            select i.StudentId).Distinct().ToListAsync(ct);
        if (others.Count == 0 || (await students.GetAsync(others, ct)).All(s => s.BranchId != branchId))
        {
            session.LeaveGroup(await dates.TodayInAsync(branchId, ct));
        }
    }

    /// <summary>One that was marked as Not held was set back. It is together again with those that are left of its group, on the day that they still share and
    /// with who still holds them all, and in the Room that these have by now. One that was left alone meanwhile comes back too, and one that left in another way does
    /// not. A group has one session of each student. Saved here, because who saves the session next looks for the others.</summary>
    /// <returns>Those that came back, with the plan that each had before.</returns>
    public async Task<IReadOnlyList<(SessionToSchedule Of, SessionPlan Before)>> ReturnAsync(SessionToSchedule of, CancellationToken ct)
    {
        if (of.Session is not { ReturnsToGroup: true, FormerGroupId: { } groupId } session || session.FormerGroupDay != session.PlannedDate || !of.Service.IsGroup)
        {
            return [];
        }

        await LockAsync([groupId], ct);
        (Guid id, DateOnly? day) = (session.Id, session.PlannedDate);
        var left = (await (
                from s in db.Sessions
                join v in db.SessionServices on s.SessionServiceId equals v.Id
                join i in db.Ieps on v.IepId equals i.Id
                where s.Id != id && s.PlannedDate == day && (s.GroupId == groupId || s.FormerGroupId == groupId && s.ReturnsToGroup)
                    && s.Status != SessionStatus.NotHeld && v.IsGroup && i.Status == IepStatus.Active
                select new { Session = s, Service = v, i.StudentId }).ToListAsync(ct))
            .Where(o => o.Session.HolderId == session.HolderId).OrderBy(o => o.Session.GroupId is null).ThenBy(o => o.Session.Id).ToList();
        HashSet<Guid> here = [.. (await students.GetAsync([.. left.Select(o => o.StudentId)], ct)).Where(s => s.BranchId == of.BranchId).Select(s => s.Id)];
        SessionToSchedule[] others =
            [.. left.Where(o => here.Contains(o.StudentId)).DistinctBy(o => o.StudentId).Select(o => new SessionToSchedule(o.Session, o.Service, o.StudentId, of.BranchId))];
        if (others.Length == 0 || Array.Exists(others, o => o.StudentId == of.StudentId))
        {
            return [];
        }

        Guid? roomId = others[0].Session.RoomId;
        (SessionToSchedule Of, SessionPlan Before)[] back = [.. others.Where(o => o.Session.GroupId is null).Append(of).Select(o => (o, o.Session.Plan))];
        foreach ((SessionToSchedule one, _) in back)
        {
            one.Session.ReturnToGroup(groupId, roomId);
        }

        await db.SaveChangesAsync(ct);
        return back;
    }

    /// <summary>After a session was started, marked as Not held or set back, or got another held date: what it says of the others of its group, and what they say of it. Each that was started
    /// is marked by the rule of <see cref="Session.CountsAsHeldWith"/>. The signature fixes a mark that is there, and does not keep one from coming. A session of
    /// another student is written in a statement, because its student is not locked.</summary>
    /// <param name="session">With the change, not saved yet.</param>
    public async Task FollowHeldAsync(Session session, CancellationToken ct)
    {
        EntityEntry<Session> entry = db.Entry(session);
        Guid[] groups =
        [
            .. new[] { session.GroupId, session.FormerGroupId, entry.Property(s => s.GroupId).OriginalValue, entry.Property(s => s.FormerGroupId).OriginalValue }
                .OfType<Guid>().Distinct(),
        ];
        if (groups.Length == 0)
        {
            return;
        }

        await LockAsync(groups, ct);
        Guid id = session.Id;
        List<Session> stored = await db.Sessions.AsNoTracking().Where(s => s.Id != id
            && (s.GroupId != null && groups.Contains(s.GroupId.Value) || s.FormerGroupId != null && groups.Contains(s.FormerGroupId.Value))).ToListAsync(ct);

        // Those of a group that starts at once are changed here already.
        var changed = db.ChangeTracker.Entries<Session>().ToDictionary(e => e.Entity.Id, e => e.Entity);
        Session[] all = [session, .. stored.Select(s => changed.GetValueOrDefault(s.Id, s))];
        List<Guid> shared = [];
        List<Guid> alone = [];
        foreach (Session one in all.Where(s => s.RecordedBy is not null))
        {
            bool isShared = one.CountsAsHeldWith(all.Where(o => o != one));
            bool isKnown = one.GroupsOfItsDay().All(groups.Contains);
            if (isShared == one.WasHeldInGroup || !isShared && (one.IsSigned || !isKnown))
            {
                continue;
            }

            if (changed.ContainsKey(one.Id))
            {
                one.SetHeldInGroup(isShared);
            }
            else
            {
                (isShared ? shared : alone).Add(one.Id);
            }
        }

        if (shared.Count > 0)
        {
            await db.Sessions.Where(s => shared.Contains(s.Id) && s.RecordedBy != null).ExecuteUpdateAsync(u => u.SetProperty(s => s.WasHeldInGroup, true), ct);
        }

        if (alone.Count > 0)
        {
            await db.Sessions.Where(s => alone.Contains(s.Id) && s.SignedAt == null).ExecuteUpdateAsync(u => u.SetProperty(s => s.WasHeldInGroup, false), ct);
        }
    }

    /// <summary>Takes all of these out of their groups, in statements, because there can be thousands. One that is open keeps its group until it is closed
    /// (<see cref="LeaveOthersElsewhereAsync"/>), but counts for the others as gone: somebody can be saving it, and the database lets it run beside another one
    /// only in their group.</summary>
    /// <param name="sessions">None of them was read to be changed.</param>
    /// <param name="branchId">Where the groups are.</param>
    public async Task LeaveAllAsync(IQueryable<Session> sessions, Guid branchId, CancellationToken ct)
    {
        IQueryable<Session> grouped = sessions.Where(s => s.GroupId != null);
        IQueryable<SchedulePlace> placed = db.SchedulePlaces.Where(p => p.GroupId != null && sessions.Any(s => s.Id == p.SessionId));
        Guid[] groups = [.. await grouped.Select(s => s.GroupId!.Value).Concat(placed.Select(p => p.GroupId!.Value)).Distinct().ToListAsync(ct)];
        if (groups.Length == 0)
        {
            return;
        }

        // The rows are only touched with the lock, so that nobody who has it waits for them.
        await LockAsync(groups, ct);
        Guid[] open = await grouped.Where(s => s.RunningSince != null).Select(s => s.Id).ToArrayAsync(ct);
        await placed.ExecuteUpdateAsync(u => u.SetProperty(p => p.GroupId, (Guid?)null), ct);

        // As Session.LeaveGroup does it.
        DateOnly today = await dates.TodayInAsync(branchId, ct);
        await grouped.Where(s => s.RunningSince == null).ExecuteUpdateAsync(
            u => u.SetProperty(s => s.FormerGroupId, s => s.RecordedBy != null || s.PlannedDate <= today ? s.GroupId : s.FormerGroupId)
                .SetProperty(s => s.FormerGroupDay, s => s.RecordedBy != null || s.PlannedDate <= today ? s.PlannedDate : s.FormerGroupDay)
                .SetProperty(s => s.ReturnsToGroup, false).SetProperty(s => s.GroupId, (Guid?)null), ct);
        await DissolveAsync(groups, open, branchId, ct);
    }

    /// <param name="left">The sessions that no longer count in them, although they are stored there.</param>
    private async Task<IReadOnlyList<Session>> DissolveAsync(Guid[] groups, Guid[] left, Guid branchId, CancellationToken ct)
    {
        if (groups.Length == 0)
        {
            return [];
        }

        await LockAsync(groups, ct);
        var sessions = await db.Sessions.Where(s => s.GroupId != null && groups.Contains(s.GroupId.Value) && !left.Contains(s.Id))
            .Select(s => new { s.Id, s.GroupId, s.Status }).ToListAsync(ct);
        var places = await db.SchedulePlaces.Where(p => p.GroupId != null && groups.Contains(p.GroupId.Value) && !left.Contains(p.SessionId))
            .Select(p => new { p.SessionId, p.GroupId }).ToListAsync(ct);

        // One that was started keeps its group: that is how it was held, and the version of a session that somebody records does not move.
        Guid[] lastSessions = [.. sessions.GroupBy(s => s.GroupId).Where(g => g.Count() == 1).SelectMany(g => g).Where(s => s.Status == SessionStatus.Planned).Select(s => s.Id)];
        Guid[] lastPlaces = [.. places.GroupBy(p => p.GroupId).Where(g => g.Count() == 1).SelectMany(g => g).Select(p => p.SessionId)];
        List<Session> last = lastSessions.Length == 0 ? [] : await db.Sessions.Where(s => lastSessions.Contains(s.Id)).ToListAsync(ct);
        if (last.Count > 0)
        {
            DateOnly today = await dates.TodayInAsync(branchId, ct);
            last.ForEach(s => s.LeaveGroup(today, returns: true));
        }

        if (lastPlaces.Length > 0)
        {
            (await db.SchedulePlaces.Where(p => lastPlaces.Contains(p.SessionId)).ToListAsync(ct)).ForEach(p => p.LeaveGroup());
        }

        return last;
    }

    private Task LockAsync(IEnumerable<Guid> groups, CancellationToken ct) => db.Database.LockManyAsync(IepLocks.SessionGroup, groups, ct);
}
