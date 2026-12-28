using BuildingBlocks.Persistence;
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
internal sealed class SessionGroupWrites(IepDbContext db, IStudentDirectory students)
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

    /// <summary>After every change that can take a session or a place out of a group, and before it is saved.</summary>
    /// <returns>The sessions in force that were the last ones of their group.</returns>
    public async Task<IReadOnlyList<Session>> FollowAsync(CancellationToken ct)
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
            [.. left.Select(e => e.Entity.Id), .. places.Select(e => e.Entity.SessionId)], ct);

        static bool IsOut(EntityEntry entry, PropertyEntry group) =>
            group.OriginalValue is not null && (entry.State == EntityState.Deleted || !Equals(group.OriginalValue, group.CurrentValue));
    }

    /// <summary>The student has left the branch, and all their sessions leave their groups, whatever became of them. The others of a group stay behind.</summary>
    public Task LeaveBranchAsync(Guid studentId, CancellationToken ct) => LeaveAllAsync(
        db.Sessions.Where(s => db.SessionServices.Any(v => v.Id == s.SessionServiceId && db.Ieps.Any(i => i.Id == v.IepId && i.StudentId == studentId))), ct);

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
            session.LeaveGroup();
        }
    }

    /// <summary>Takes all of these out of their groups, in statements, because there can be thousands. One that is open keeps its group until it is closed
    /// (<see cref="LeaveOthersElsewhereAsync"/>), but counts for the others as gone: somebody can be saving it, and the database lets it run beside another one
    /// only in their group.</summary>
    /// <param name="sessions">None of them was read to be changed.</param>
    public async Task LeaveAllAsync(IQueryable<Session> sessions, CancellationToken ct)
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
        await grouped.Where(s => s.RunningSince == null).ExecuteUpdateAsync(u => u.SetProperty(s => s.GroupId, (Guid?)null), ct);
        await DissolveAsync(groups, open, ct);
    }

    /// <param name="left">The sessions that no longer count in them, although they are stored there.</param>
    private async Task<IReadOnlyList<Session>> DissolveAsync(Guid[] groups, Guid[] left, CancellationToken ct)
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
        last.ForEach(s => s.LeaveGroup());
        if (lastPlaces.Length > 0)
        {
            (await db.SchedulePlaces.Where(p => lastPlaces.Contains(p.SessionId)).ToListAsync(ct)).ForEach(p => p.LeaveGroup());
        }

        return last;
    }

    private Task LockAsync(IEnumerable<Guid> groups, CancellationToken ct) => db.Database.LockManyAsync(IepLocks.SessionGroup, groups, ct);
}
