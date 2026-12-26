using Diagnosis.Contracts.CareTeam;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure;

internal sealed class CareTeamDirectory(DiagnosisDbContext db) : ICareTeamDirectory
{
    public async Task<IReadOnlyList<CareTeamMembership>> GetMembersAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default) =>
        await db.CareTeamMembers.AsNoTracking().Where(m => studentIds.Contains(m.StudentId) && m.RemovedAt == null)
            .Select(m => new CareTeamMembership(m.StudentId, m.UserId)).ToListAsync(ct);
}
