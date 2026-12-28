using Iep.Application.Features.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Reports;

/// <summary>What the system does to the progress reports, by nobody's hand. Nobody is told of a Draft that it prepares. Whoever calls it has taken the lock of the
/// student's IEPs, and saves.</summary>
internal sealed class SystemReportWrites(IepDbContext db)
{
    /// <summary>A Draft, unless no Complete session was held in the period.</summary>
    /// <param name="term">Only of a Term report.</param>
    /// <param name="follows">The published version that it follows; null for a report of its own.</param>
    public async Task PrepareAsync(
        Guid iepId, ReportKind kind, PickedTerm? term, ReportPeriod period, ProgressReport? follows, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.Sessions.OfIep(db, iepId).CompleteIn(period).AnyAsync(ct))
        {
            var report = ProgressReport.Of(iepId, kind, term, period, null, now, follows);
            db.ProgressReports.Add(report);
            db.History.Add(ReportWrites.LineOf(report, IepHistoryKind.ReportPrepared, null, now));
        }
    }

    /// <summary>The Final report of an IEP that is Completed. It follows the one that was published before the IEP was reopened, when that is still
    /// there.</summary>
    /// <param name="endedOn">In the branch of the student.</param>
    public async Task PrepareFinalAsync(IndividualPlan iep, DateOnly endedOn, DateTimeOffset now, CancellationToken ct) => await PrepareAsync(
        iep.Id, ReportKind.Final, null, new ReportPeriod(iep.StartDate!.Value, endedOn), await PublishedFinalAsync(iep.Id, ct), now, ct);

    /// <summary>The IEP is Active again. A Draft of its Final report tells of an end that did not hold, and so does a published one, which gets that day.</summary>
    /// <param name="reason">Of the reopening.</param>
    public async Task FollowReopeningAsync(Guid iepId, string reason, DateTimeOffset now, CancellationToken ct)
    {
        foreach (ProgressReport draft in await db.ProgressReports
            .Where(r => r.IepId == iepId && r.Kind == ReportKind.Final && r.Status == ReportStatus.Draft).ToListAsync(ct))
        {
            Discard(draft, ReportDiscardCode.IepReopened, now);
        }

        // One that has the day of an earlier reopening keeps it: it was that end that it tells of.
        if (await PublishedFinalAsync(iepId, ct) is { IepReopenedAt: null } published)
        {
            published.MarkIepReopened(reason, now);
        }
    }

    /// <param name="draft">A Draft.</param>
    public void Discard(ProgressReport draft, ReportDiscardCode code, DateTimeOffset now)
    {
        draft.Discard(code, now);
        db.History.Add(ReportWrites.LineOf(
            draft, IepHistoryKind.ReportDiscardedBySystem, null, now, new IepChange("reasonCode", null, IepValue.Of(code.ToString()))));
    }

    private Task<ProgressReport?> PublishedFinalAsync(Guid iepId, CancellationToken ct) => db.ProgressReports
        .Where(r => r.IepId == iepId && r.Kind == ReportKind.Final && r.Status == ReportStatus.Published)
        .OrderByDescending(r => r.PublishedAt).FirstOrDefaultAsync(ct);
}
