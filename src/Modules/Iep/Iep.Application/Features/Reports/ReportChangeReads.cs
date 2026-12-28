using Iep.Application.Features.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Reports;

/// <summary>Whether what a published report was made of changed after it was published: a session of its period became Complete, or the record of a Complete one
/// changed. What the guardians are shown of the IEP is another matter, and so is the family role.</summary>
internal sealed class ReportChangeReads(IepDbContext db)
{
    /// <summary>Those of the reports of one IEP that this is true of. Two queries, however many there are.</summary>
    public async Task<IReadOnlySet<Guid>> OfAsync(Guid iepId, IEnumerable<ProgressReport> reports, CancellationToken ct)
    {
        ProgressReport[] published = [.. reports.Where(r => r.Status == ReportStatus.Published)];
        if (published.Length == 0)
        {
            return new HashSet<Guid>();
        }

        DateTimeOffset first = published.Min(r => r.PublishedAt!.Value);
        var completed = await db.Sessions.AsNoTracking().OfIep(db, iepId)
            .Where(s => s.Status == SessionStatus.Complete && (s.CompletedAt ?? s.SignedAt) > first)
            .Select(s => new { s.HeldDate, At = s.CompletedAt ?? s.SignedAt }).ToListAsync(ct);
        List<SessionChange> changes = await db.SessionChanges.AsNoTracking().OfIep(db, iepId)
            .Where(c => c.Status == SessionChangeStatus.Accepted && c.DecidedAt > first || c.Status == SessionChangeStatus.Applied && c.MadeAt > first)
            .ToListAsync(ct);
        return published.Where(r => completed.Exists(s => s.At > r.PublishedAt && r.Period.Holds(s.HeldDate))
            || changes.Exists(c => (c.DecidedAt ?? c.MadeAt) > r.PublishedAt && r.Period.IsChangedBy(c.ReadBefore(), c.ReadAfter()))).Select(r => r.Id).ToHashSet();
    }
}
