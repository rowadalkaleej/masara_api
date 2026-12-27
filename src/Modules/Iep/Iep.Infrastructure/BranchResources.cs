using Iep.Contracts;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Infrastructure;

internal sealed class BranchResources(IepDbContext db) : IBranchResources
{
    public async Task<IReadOnlyList<RoomSummary>> GetActiveRoomsAsync(Guid branchId, CancellationToken ct = default) =>
        await db.Rooms.AsNoTracking().Where(r => r.BranchId == branchId && r.IsActive)
            .OrderBy(r => r.Name).Select(r => new RoomSummary(r.Id, r.Name)).ToListAsync(ct);

    public async Task<bool> IsTeacherAbsentAsync(Guid branchId, Guid teacherId, DateOnly date, CancellationToken ct = default) =>
        (await GetAbsencesAsync(branchId, [teacherId], date, date, ct)).Count > 0;

    public async Task<IReadOnlyList<TeacherAbsenceSummary>> GetAbsencesAsync(
        Guid branchId, IEnumerable<Guid> teacherIds, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Guid[] ids = [.. teacherIds.Distinct()];
        return await db.TeacherAbsences.AsNoTracking()
            .Where(a => a.BranchId == branchId && ids.Contains(a.TeacherId) && a.StartDate <= to && a.EndDate >= from)
            .OrderBy(a => a.StartDate).ThenBy(a => a.Id)
            .Select(a => new TeacherAbsenceSummary(a.TeacherId, a.StartDate, a.EndDate)).ToListAsync(ct);
    }
}
