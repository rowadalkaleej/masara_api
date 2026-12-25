using Diagnosis.Contracts.Sections;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure;

internal sealed class SectionReturnReasons(DiagnosisDbContext db) : ISectionReturnReasons
{
    public Task<string?> GetAsync(Guid sectionId, CancellationToken ct = default) =>
        db.Sections.Where(s => s.Id == sectionId).Select(s => s.ReturnReason).SingleOrDefaultAsync(ct);
}
