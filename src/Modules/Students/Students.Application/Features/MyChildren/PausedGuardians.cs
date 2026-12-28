using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.MyChildren;

internal sealed class PausedGuardians(StudentsDbContext db) : IPausedGuardians
{
    /// <summary>Not for a child who left: lifting the suspension does not give the sign-in back then.</summary>
    public async Task<bool> IsPausedAsync(Guid guardianUserId, CancellationToken ct = default) =>
        await ParentAccess.SuspendedLinks(db).AnyAsync(g => g.UserId == guardianUserId
            && db.Students.Any(s => s.Id == g.StudentId && (s.Status == StudentStatus.Suspended || s.Status == StudentStatus.Applicant)), ct)
        && !await ParentAccess.Links(db).AnyAsync(g => g.UserId == guardianUserId, ct);
}
