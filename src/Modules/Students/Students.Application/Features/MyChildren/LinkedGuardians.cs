using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.MyChildren;

internal sealed class LinkedGuardians(StudentsDbContext db) : ILinkedGuardians
{
    public async Task<IReadOnlySet<Guid>> AmongAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds];
        return ids.Length == 0
            ? new HashSet<Guid>()
            : (await db.Guardians.Where(g => ids.Contains(g.UserId)).Select(g => g.UserId).Distinct().ToListAsync(ct)).ToHashSet();
    }
}
