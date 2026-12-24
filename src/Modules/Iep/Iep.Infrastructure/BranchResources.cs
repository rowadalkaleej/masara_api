using Iep.Contracts;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Infrastructure;

internal sealed class BranchResources(IepDbContext db) : IBranchResources
{
    public async Task<IReadOnlyList<RoomSummary>> GetActiveRoomsAsync(Guid branchId, CancellationToken ct = default) =>
        await db.Rooms.AsNoTracking().Where(r => r.BranchId == branchId && r.IsActive)
            .OrderBy(r => r.Name).Select(r => new RoomSummary(r.Id, r.Name)).ToListAsync(ct);

    public Task<bool> IsTeacherAbsentAsync(Guid branchId, Guid teacherId, DateOnly date, CancellationToken ct = default) =>
        db.TeacherAbsences.AsNoTracking()
            .AnyAsync(a => a.BranchId == branchId && a.TeacherId == teacherId && a.StartDate <= date && a.EndDate >= date, ct);
}
