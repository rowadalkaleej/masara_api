using BuildingBlocks.Persistence;
using Diagnosis.Domain.CareTeam;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.CareTeam;

/// <summary>Joining and leaving a care team. A section can be given to someone at the moment they are added or removed, so
/// the changes of one person on one team run one after the other.</summary>
internal sealed class CareTeamWrites(DiagnosisDbContext db, DiagnosisAccess access, TimeProvider clock)
{
    public Task LockAsync(Guid studentId, Guid userId, CancellationToken ct) =>
        db.Database.LockPairAsync("diagnosis.care_team", studentId, userId, ct);

    /// <summary>Adds the user, whom the caller found to work in the student's branch; the handler saves.</summary>
    /// <returns>False when they are on the care team already.</returns>
    public async Task<bool> JoinAsync(Guid studentId, Guid userId, CancellationToken ct)
    {
        await LockAsync(studentId, userId, ct);
        if (await db.CareTeamMembers.AnyAsync(m => m.StudentId == studentId && m.UserId == userId && m.RemovedAt == null, ct))
        {
            return false;
        }

        db.CareTeamMembers.Add(CareTeamMember.Add(studentId, userId, access.UserId, clock.GetUtcNow()));
        return true;
    }
}
