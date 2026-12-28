using BuildingBlocks.Erasure;
using Microsoft.EntityFrameworkCore;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>The requests and the holds of the student stay on the bare id, and lose what names a person and what somebody wrote. A message that is still to be
/// sent keeps its contact until then.</summary>
internal sealed class ErasureRequestsEraser(StudentsDbContext db) : IStudentEraser
{
    public async Task EraseAsync(StudentErasure erasure, CancellationToken ct)
    {
        await db.ErasureRequests.Where(r => r.StudentId == erasure.StudentId).ExecuteUpdateAsync(r => r
            .SetProperty(x => x.Name, (string?)null)
            .SetProperty(x => x.Relation, (string?)null)
            .SetProperty(x => x.Contact, (string?)null)
            .SetProperty(x => x.GuardianshipProof, (string?)null)
            .SetProperty(x => x.ExtensionReason, (string?)null)
            .SetProperty(x => x.DecisionNote, (string?)null), ct);
        await db.ErasureHolds.Where(h => h.StudentId == erasure.StudentId).ExecuteUpdateAsync(h => h.SetProperty(x => x.Note, (string?)null), ct);
    }
}
