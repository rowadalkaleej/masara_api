using Iep.Contracts;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Infrastructure;

internal sealed class FamilyActivities(IepDbContext db) : IFamilyActivities
{
    public async Task<IReadOnlyList<StudentFamilyActivities>> GetAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        List<IndividualPlan> active = await db.Ieps.AsNoTracking().Include(i => i.Objectives).Include(i => i.FamilyPractices).AsSplitQuery()
            .Where(i => studentIds.Contains(i.StudentId) && i.Status == IepStatus.Active).ToListAsync(ct);
        return [.. active.Select(i => new StudentFamilyActivities(i.StudentId, i.Id, [.. i.ToDoAtHome().Select(ItemOf)]))];
    }

    public async Task<IReadOnlySet<Guid>> WhichAreActiveAsync(IReadOnlyCollection<Guid> iepIds, CancellationToken ct = default) =>
        (await db.Ieps.Where(i => iepIds.Contains(i.Id) && i.Status == IepStatus.Active).Select(i => i.Id).ToListAsync(ct)).ToHashSet();

    private static FamilyActivity ItemOf(ActivityAtHome a) => new(
        a.SourceId, a.IsSuggested, a.Objective.Id, new IepText(a.Objective.PerformanceAr, a.Objective.PerformanceEn),
        new IepText(a.Instruction.Ar, a.Instruction.En));
}
