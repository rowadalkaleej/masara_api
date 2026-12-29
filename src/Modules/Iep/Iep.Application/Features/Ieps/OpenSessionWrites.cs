using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>What becomes of the Planned sessions when their student moves to another branch, or when who holds them leaves the care team. None is removed and none
/// loses its day: a Supervisor gives them to somebody else. There can be thousands, so each step is one statement.</summary>
internal sealed class OpenSessionWrites(IepDbContext db, CareTeamReads careTeams, BranchDateReads dates, TimeProvider clock)
{
    /// <summary>The Planned ones have no Room of another branch any more, and from today on it is noted since when those are held by somebody without access. The
    /// caller holds the lock of the student.</summary>
    /// <param name="student">With the branch in which they are now.</param>
    public async Task LeaveBranchAsync(StudentSummary student, CancellationToken ct)
    {
        await LeaveRoomsElsewhereAsync(student, ct);
        Guid[] withAccess = [.. await careTeams.WithAccessAsync(student, ct)];
        await DoubtAsync(student, PlannedOf(student.Id).Where(s => !withAccess.Contains(s.SubstituteId ?? s.ProviderId)), ct);
    }

    /// <summary>The Planned ones have no Room of another branch any more.</summary>
    /// <param name="student">With the branch in which they are now.</param>
    public Task LeaveRoomsElsewhereAsync(StudentSummary student, CancellationToken ct)
    {
        Guid branchId = student.BranchId;
        return PlannedOf(student.Id).Where(s => s.RoomId != null && !db.Rooms.Any(r => r.Id == s.RoomId && r.BranchId == branchId))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RoomId, (Guid?)null), ct);
    }

    /// <summary>The same note for the sessions of one person who left the care team.</summary>
    public Task LeaveCareTeamAsync(StudentSummary student, Guid userId, CancellationToken ct) =>
        DoubtAsync(student, PlannedOf(student.Id).Where(Session.HeldBy(userId)), ct);

    /// <summary>For a Planned session that a move did not take the Room off: its student moved before a move did that, or it was not Planned then and is again.</summary>
    /// <param name="branchId">Where its student is now.</param>
    public async Task LeaveRoomElsewhereAsync(Session session, Guid branchId, CancellationToken ct)
    {
        if (session is { IsPlanned: true, RoomId: { } room } && !await db.Rooms.AnyAsync(r => r.Id == room && r.BranchId == branchId, ct))
        {
            session.LeaveRoom();
        }
    }

    private async Task DoubtAsync(StudentSummary student, IQueryable<Session> held, CancellationToken ct)
    {
        (DateOnly today, DateTimeOffset now) = (await dates.TodayAsync(student, ct), clock.GetUtcNow());
        await held.Where(s => s.PlannedDate >= today).ExecuteUpdateAsync(u => u.SetProperty(s => s.HolderInDoubtSince, (DateTimeOffset?)now), ct);
    }

    private IQueryable<Session> PlannedOf(Guid studentId) => db.Sessions.Where(s => s.Status == SessionStatus.Planned
        && db.SessionServices.Any(v => v.Id == s.SessionServiceId && db.Ieps.Any(i => i.Id == v.IepId && i.StudentId == studentId)));
}
