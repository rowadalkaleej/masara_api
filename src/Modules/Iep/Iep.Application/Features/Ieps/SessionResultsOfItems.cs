using Diagnosis.Contracts.Sections;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

internal sealed class SessionResultsOfItems(IepDbContext db, ProgressReads progress) : ISessionResultsOfItems
{
    private const int Shown = 3;

    public async Task<IReadOnlyDictionary<Guid, LinkedSessionResults>> GetAsync(
        Guid studentId, IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct = default)
    {
        // One that was cancelled as a Draft has no start date: it never ran.
        IndividualPlan? iep = await db.Ieps.AsNoTracking().Include(i => i.Points).Include(i => i.Objectives).AsSplitQuery()
            .Where(i => i.StudentId == studentId && (i.Status == IepStatus.Active || i.EndedAt != null && i.StartDate != null))
            .OrderByDescending(i => i.Status == IepStatus.Active).ThenByDescending(i => i.EndedAt).ThenByDescending(i => i.Id).FirstOrDefaultAsync(ct);
        if (iep is null)
        {
            return new Dictionary<Guid, LinkedSessionResults>();
        }

        var linked = iep.Points.Where(p => p.ObjectiveId is not null && skillItemIds.Contains(p.SkillItemId))
            .ToDictionary(p => p.SkillItemId, p => iep.Objectives.Single(o => o.Id == p.ObjectiveId));
        IReadOnlyDictionary<Guid, ObjectiveProgress> now = await progress.OfAsync([.. linked.Values.Distinct()], ct);
        return linked.Select(l => (SkillItem: l.Key, Objective: l.Value, Counted: now[l.Value.Id].Points.Where(p => !p.IsBelowMinimum).TakeLast(Shown).ToArray()))
            .Where(l => l.Counted.Length > 0)
            .ToDictionary(l => l.SkillItem, l => new LinkedSessionResults(
                l.Objective.PerformanceAr, l.Objective.PerformanceEn, l.Objective.MeasurementType.ToString(),
                l.Objective.UnitAr is null && l.Objective.UnitEn is null ? null : new UnitName(l.Objective.UnitAr, l.Objective.UnitEn),
                [.. l.Counted.Select(p => new LinkedSessionResult(p.HeldDate, p.Shown))]));
    }
}
