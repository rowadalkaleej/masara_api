using Iep.Application.Features.Ieps;
using Iep.Contracts.Ieps;
using Iep.Contracts.Reports;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Reports;

internal sealed record StaffView(ReportDecisions Decisions, ReportInformation Information);

/// <summary>What the staff read with a report beside its content (glossary: Staff view). Each thing is read where it is kept, as it is now. The number of queries is
/// the same whatever there is.</summary>
internal sealed class StaffViewReads(IepDbContext db, IepReads ieps, ReviewFlagReads flags)
{
    /// <param name="objectives">Those that the report is about.</param>
    /// <param name="access">The caller's. They may read the report.</param>
    /// <param name="zone">Of the branch of the student.</param>
    public async Task<StaffView> OfAsync(
        ProgressReport report, IReadOnlyList<ReportObjective> objectives, StudentIepRights access, TimeZoneInfo zone, CancellationToken ct)
    {
        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Objectives).SingleAsync(i => i.Id == report.IepId, ct);
        Dictionary<Guid, SessionService> services = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToDictionaryAsync(s => s.Id, ct);
        return new StaffView(
            new ReportDecisions(MasteryOf(iep), await ChangesAsync(), await RemovalsAsync(), iep.Version),
            new ReportInformation(await FlagsAsync(), await SessionsAsync()));

        async Task<IReadOnlyList<ReportSessionChange>> ChangesAsync()
        {
            List<(SessionChange Change, Session Session, KeptRecord Before, KeptRecord After)> waiting = (await (
                from c in db.SessionChanges.AsNoTracking().OfIep(db, iep.Id)
                join s in db.Sessions.AsNoTracking() on c.SessionId equals s.Id
                where c.Status == SessionChangeStatus.Waiting
                orderby c.MadeAt, c.Id
                select new { Change = c, Session = s }).ToListAsync(ct))
                .ConvertAll(w => (w.Change, w.Session, Before: w.Change.ReadBefore(), After: w.Change.ReadAfter()))
                .FindAll(w => report.Period.Holds(w.Before.Details.HeldDate) || report.Period.Holds(w.After.Details.HeldDate));
            IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(waiting.Select(w => w.Change.MadeBy), ct);
            return waiting.ConvertAll(w => new ReportSessionChange(
                w.Change.Id, ItemOf(w.Session), people[w.Change.MadeBy], w.Change.MadeAt, w.Change.Reason, SessionRecordReads.RecordOf(w.Before, iep),
                SessionRecordReads.RecordOf(w.After, iep)));
        }

        // Only a signed session has one, and an Incomplete one can be without a held date.
        async Task<IReadOnlyList<ReportFileRemoval>> RemovalsAsync()
        {
            var waiting = (await (
                from r in db.SessionFileRemovals.AsNoTracking()
                join s in db.Sessions.AsNoTracking().OfIep(db, iep.Id) on r.SessionId equals s.Id
                join f in db.SessionFiles.Where(SessionFile.IsThere) on r.FileId equals f.Id
                where r.Status == SessionChangeStatus.Waiting
                orderby r.MadeAt, r.Id
                select new { Removal = r, Session = s, f.FileName }).ToListAsync(ct))
                .FindAll(w => report.Period.Holds(w.Session.HeldDate ?? w.Session.PlannedDate));
            IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(waiting.Select(w => w.Removal.MadeBy), ct);
            return waiting.ConvertAll(w => new ReportFileRemoval(
                w.Removal.Id, ItemOf(w.Session), w.FileName, w.Removal.Kind.ToString(), people[w.Removal.MadeBy], w.Removal.MadeAt, w.Removal.Reason));
        }

        async Task<IReadOnlyList<ReportFlag>> FlagsAsync()
        {
            ILookup<Guid, ReviewFlag> open = await flags.OpenOfAsync(iep, ct);
            return
            [
                .. objectives.SelectMany(o => open[o.ObjectiveId], (o, f) => new ReportFlag(
                    o.ObjectiveId, new IepText(o.Performance.Ar, o.Performance.En), f.Kind.ToString(), BranchDateReads.DateIn(zone, f.RaisedAt))),
            ];
        }

        // A session counts by the day on which it was held, and by the planned one while the reader is given no other.
        async Task<IReadOnlyList<ReportSession>> SessionsAsync()
        {
            (DateOnly first, DateOnly last) = (report.FirstDay, report.LastDay);
            List<Session> started = await db.Sessions.AsNoTracking().OfIep(db, iep.Id)
                .Where(s => s.Status == SessionStatus.Draft || s.SignedAt != null)
                .Where(s => s.HeldDate >= first && s.HeldDate <= last || s.PlannedDate >= first && s.PlannedDate <= last).ToListAsync(ct);
            return
            [
                .. started.Where(s => s.IsInWork || IsLate(s)).Select(ItemOf).Where(s => report.Period.Holds(s.HeldDate ?? s.PlannedDate))
                    .OrderBy(s => s.HeldDate ?? s.PlannedDate).ThenBy(s => s.Service.NameEn, StringComparer.Ordinal).ThenBy(s => s.Number).ThenBy(s => s.Id),
            ];
        }

        ReportSession ItemOf(Session s) => new(
            s.Id, IepReads.Entry(services[s.SessionServiceId].Entry), s.Number, s.PlannedDate, SessionReads.IsHidden(s, access) ? null : s.HeldDate,
            s.Status.ToString(), IsLate(s), s.Version);

        bool IsLate(Session s) => s.IsEnteredLate(BranchDateReads.DateIn(zone, s.SignedAt));
    }

    /// <summary>Nobody confirms anything on an IEP that ended.</summary>
    private static ReportMastery[] MasteryOf(IndividualPlan iep) => iep.Status != IepStatus.Active ? [] :
    [
        .. IepReads.InOrder(iep.Objectives.Where(o => o.Status == IepObjectiveStatus.RuleMet))
            .Select(o => new ReportMastery(o.Id, new IepText(o.PerformanceAr, o.PerformanceEn))),
    ];
}
