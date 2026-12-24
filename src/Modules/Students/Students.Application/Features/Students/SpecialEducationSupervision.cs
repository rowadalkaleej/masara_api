using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

internal sealed class SpecialEducationSupervision(StudentsDbContext db, IUserDirectory users) : ISpecialEducationSupervision
{
    public async Task<bool> CanActAsSupervisorAsync(Guid userId, Guid studentId, CancellationToken ct = default) =>
        (await WhereCanActAsSupervisorAsync(userId, [studentId], ct)).Count > 0;

    public async Task<IReadOnlyList<Guid>> WhereCanActAsSupervisorAsync(Guid userId, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        if (studentIds.Count == 0)
        {
            return [];
        }

        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(userId, ct);
        if (!held.IsHeadSupervisor && held.SupervisorBranchIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. studentIds.Distinct()];
        Guid[] branches = [.. held.SupervisorBranchIds];
        return await db.Students.AsNoTracking()
            .Where(s => ids.Contains(s.Id) && (held.IsHeadSupervisor || branches.Contains(s.BranchId)))
            .Select(s => s.Id).ToListAsync(ct);
    }
}
