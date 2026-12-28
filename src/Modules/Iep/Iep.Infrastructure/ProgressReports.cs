using Iep.Contracts;
using Iep.Domain.Reports;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Infrastructure;

internal sealed class ProgressReports(IepDbContext db) : IProgressReports
{
    public async Task<IReadOnlyList<ProgressReportReference>> GetAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default) =>
        await db.ProgressReports.AsNoTracking().Where(r => reportIds.Contains(r.Id))
            .Join(db.Ieps, r => r.IepId, i => i.Id, (r, i) => new ProgressReportReference(
                r.Id, i.StudentId, r.Status == ReportStatus.Published, r.FirstDay, r.LastDay)).ToListAsync(ct);
}
