using BuildingBlocks.Definitions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Infrastructure;

/// <summary>The IEPs that hold an entry of the catalog, or an Education subject, whatever their status: each IEP once, also when
/// it has the entry in several places. An entry that was only suggested counts too. And what stayed of
/// the IEPs of erased students, which names entries by their id only.</summary>
internal sealed class IepUsageProvider(IepDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
    [
        new("iep.ieps", await db.Ieps.Where(i => i.AgeRangeId == definitionId || i.TemplateId == definitionId).Select(i => i.Id)
            .Union(db.Goals.Where(g => g.DomainId == definitionId || g.SubjectId == definitionId).Select(g => g.IepId))
            .Union(db.Points.Where(p => p.SkillItemId == definitionId).Select(p => p.IepId))
            .Union(db.Objectives.Where(o => o.CatalogObjectiveId == definitionId || o.StrategyId == definitionId).Select(o => o.IepId))
            .Union(db.ObjectiveSources.Where(s => s.DiagnosisId == definitionId).Select(s => s.IepId))
            .Union(db.PresentLevels.Where(l => l.DomainId == definitionId).Select(l => l.IepId))
            .Union(db.SessionServices.Where(s => s.ServiceId == definitionId).Select(s => s.IepId))
            .Union(db.SupportServices.Where(s => s.ServiceId == definitionId).Select(s => s.IepId))
            .Union(db.Accommodations.Where(a => a.AccommodationId == definitionId).Select(a => a.IepId))
            .Union(db.AccommodationSubjects.Where(s => s.SubjectId == definitionId).Select(s => s.IepId))
            .Union(db.BehaviourStrategies.Where(s => s.StrategyId == definitionId).Select(s => s.IepId))
            .Union(db.SessionForms.Where(f => f.SessionFormId == definitionId).Select(f => f.IepId))
            .CountAsync(ct)),
        new("iep.anonymous_ieps", await db.AnonymousGoals.CountAsync(g => g.DomainId == definitionId || g.SubjectId == definitionId, ct)
            + await db.AnonymousObjectives.CountAsync(o => o.CatalogObjectiveId == definitionId, ct)
            + await db.AnonymousSessionResults.CountAsync(r => r.ServiceId == definitionId, ct)),
    ];
}
