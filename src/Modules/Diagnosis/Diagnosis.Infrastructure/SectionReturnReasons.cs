using Diagnosis.Contracts.Sections;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure;

internal sealed class SectionReturnReasons(DiagnosisDbContext db) : ISectionReturnReasons
{
    public async Task<IReadOnlyDictionary<Guid, string>> GetManyAsync(IReadOnlyCollection<Guid> sectionIds, CancellationToken ct = default) =>
        await db.Sections.Where(s => sectionIds.Contains(s.Id) && s.ReturnReason != null).ToDictionaryAsync(s => s.Id, s => s.ReturnReason!, ct);
}
