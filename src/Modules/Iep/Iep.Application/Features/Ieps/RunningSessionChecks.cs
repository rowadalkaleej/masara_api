using BuildingBlocks.Persistence;
using Iep.Domain;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>The one rule for what is in the way of a start: the student, who holds the session and its Room are each in one running session at most, whatever
/// the IEP or the branch. The sessions of one group run together.</summary>
internal sealed class RunningSessionChecks(IepDbContext db, IepAccess access)
{
    /// <summary>For a start, which has the locks of the students already. What runs is read after it.</summary>
    /// <param name="wanted">One session, or those of a group.</param>
    public async Task LockAsync(IReadOnlyCollection<SessionUse> wanted, CancellationToken ct)
    {
        await db.Database.LockManyAsync(IepLocks.RunningTeacher, wanted.Select(w => w.TeacherId), ct);
        await db.Database.LockManyAsync(IepLocks.RunningRoom, wanted.Select(w => w.RoomId).OfType<Guid>(), ct);
    }

    /// <summary>The first thing that is in the way of the start, with the session in whose way it is; null for none. In which other session it is, is only for
    /// who may record that one: nobody else reads that it runs.</summary>
    public async Task<(Error Refusal, Guid SessionId)?> RefusalOfAsync(IReadOnlyCollection<SessionUse> wanted, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<SessionUse> running = await RunningWithAsync(wanted, now, ct);
        foreach (SessionUse use in wanted)
        {
            if (use.BusyWith(running) is [(BusyPart part, SessionUse by), ..])
            {
                return (await RefusalOfAsync(part, by, ct), use.SessionId);
            }
        }

        return null;
    }

    private async Task<Error> RefusalOfAsync(BusyPart part, SessionUse by, CancellationToken ct)
    {
        Error refusal = IepErrors.SessionBusy(part);
        if (part == BusyPart.Room)
        {
            refusal = refusal.WithExtension("roomId", by.RoomId)
                .WithExtension("roomName", await db.Rooms.Where(r => r.Id == by.RoomId).Select(r => r.Name).SingleAsync(ct));
        }

        Session running = await db.Sessions.AsNoTracking().SingleAsync(s => s.Id == by.SessionId, ct);
        return (await access.ToStudentAsync(by.StudentId, ct)).MayRecord(running) ? refusal.WithExtension("runningSessionId", running.Id) : refusal;
    }

    /// <summary>The same when the database refused to save the start, because a writer that took no lock was faster. It says who or what is busy, and nothing about
    /// the other session. Null when it refused something else.</summary>
    public static Error? RefusalOf(DbUpdateException refused) =>
        refused.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation } violation
            ? violation.ConstraintName switch
            {
                "ex_iep_sessions_running_teacher" => IepErrors.SessionBusy(BusyPart.Teacher),
                "ex_iep_sessions_running_room" => IepErrors.SessionBusy(BusyPart.Room),
                _ => null,
            }
            : null;

    /// <summary>The running sessions that share something with one of these, the one that runs longest first.</summary>
    public async Task<IReadOnlyList<SessionUse>> RunningWithAsync(IReadOnlyCollection<SessionUse> wanted, DateTimeOffset now, CancellationToken ct)
    {
        Guid[] students = [.. wanted.Select(w => w.StudentId).Distinct()];
        Guid[] teachers = [.. wanted.Select(w => w.TeacherId).Distinct()];
        Guid[] rooms = [.. wanted.Select(w => w.RoomId).OfType<Guid>().Distinct()];
        return await (
            from s in db.Sessions.Where(Session.RunningAt(now))
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            join i in db.Ieps on v.IepId equals i.Id
            where students.Contains(i.StudentId) || teachers.Contains(s.SubstituteId ?? s.ProviderId) || s.RoomId != null && rooms.Contains(s.RoomId.Value)
            orderby s.RunningSince, s.Id
            select new SessionUse(s.Id, i.StudentId, s.SubstituteId ?? s.ProviderId, s.RoomId, s.GroupId)).ToListAsync(ct);
    }
}
