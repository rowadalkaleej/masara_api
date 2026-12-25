using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.MyChildren;

/// <summary>The branches of the children in <see cref="ParentAccess.Links"/>.</summary>
internal sealed class GuardianBranches(StudentsDbContext db) : IGuardianBranches
{
    public async Task<IReadOnlySet<Guid>> GetBranchIdsAsync(Guid guardianUserId, CancellationToken ct = default) =>
        (await ParentAccess.Links(db).Where(g => g.UserId == guardianUserId)
            .Join(db.Students, g => g.StudentId, s => s.Id, (g, s) => s.BranchId)
            .Distinct().ToListAsync(ct)).ToHashSet();
}
