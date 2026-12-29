using Iep.Contracts;
using Iep.Domain.Reports;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Infrastructure;

internal sealed class ProgressReports(IepDbContext db) : IProgressReports
{
    public async Task<IReadOnlyList<ProgressReportReference>> GetAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default)
    {
        var asked = await db.ProgressReports.AsNoTracking().Where(r => reportIds.Contains(r.Id))
            .Join(db.Ieps, r => r.IepId, i => i.Id, (r, i) => new { r.Id, r.RootId, r.PublishedAt, r.FirstDay, r.LastDay, i.StudentId }).ToListAsync(ct);
        Guid[] roots = [.. asked.Select(r => r.RootId).Distinct()];

        // At most one version of a report is in one of these states.
        var newest = await db.ProgressReports.AsNoTracking()
            .Where(r => roots.Contains(r.RootId) && (r.Status == ReportStatus.Published || r.Status == ReportStatus.Withdrawn))
            .Select(r => new { r.Id, r.RootId, r.Status, r.FirstDay, r.LastDay }).ToDictionaryAsync(r => r.RootId, ct);
        return asked.ConvertAll(r =>
        {
            // Only the Supervisors and the care team know of a Draft, also of one that follows a published version.
            var last = r.PublishedAt is null ? null : newest.GetValueOrDefault(r.RootId);
            return new ProgressReportReference(
                r.Id, r.RootId, last?.Id ?? r.Id, r.StudentId, last?.Status == ReportStatus.Published, last?.Status == ReportStatus.Withdrawn,
                last?.FirstDay ?? r.FirstDay, last?.LastDay ?? r.LastDay);
        });
    }

    public async Task<ILookup<Guid, Guid>> GetOpenedByAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default) =>
        (await db.ProgressReports.Where(asked => reportIds.Contains(asked.Id))
            .Join(db.ProgressReports, asked => asked.RootId, r => r.RootId, (asked, r) => new { asked.Id, VersionId = r.Id })
            .Join(db.ReportOpenings, r => r.VersionId, o => o.ReportId, (r, o) => new { r.Id, o.GuardianId })
            .Distinct().ToListAsync(ct)).ToLookup(o => o.Id, o => o.GuardianId);
}
