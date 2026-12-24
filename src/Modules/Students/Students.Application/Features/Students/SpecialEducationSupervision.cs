using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

internal sealed class SpecialEducationSupervision(StudentsDbContext db, IUserDirectory users) : ISpecialEducationSupervision
{
    public async Task<bool> CanActAsSupervisorAsync(Guid userId, Guid studentId, CancellationToken ct = default)
    {
        Guid? branchId = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => (Guid?)s.BranchId).SingleOrDefaultAsync(ct);
        if (branchId is not { } branch)
        {
            return false;
        }

        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(userId, ct);
        return held.IsHeadSupervisor || held.SupervisorBranchIds.Contains(branch);
    }
}
