using BuildingBlocks.Definitions;
using Diagnosis.Contracts;
using Diagnosis.Domain.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure;

/// <summary>
/// Categories and diagnoses for the shared <see cref="IDefinitionDirectory"/> (types <c>diagnosis.category</c> and
/// <c>diagnosis.diagnosis</c>), so Education checks teacher diagnoses and group and programme diagnosis categories by id
/// without reading this schema. A category is effectively active when it and every parent are active; a diagnosis
/// when it is Active (not Draft, D5) and its category is effectively active.
/// </summary>
internal sealed class DiagnosisDefinitionSource(DiagnosisDbContext db) : IDefinitionSource
{
    public string Module => DiagnosisPermissions.Module;

    public async Task<IReadOnlyList<DefinitionSummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        Guid[] wanted = [.. ids];
        List<DiagnosisDefinition> diagnoses = await db.Diagnoses.AsNoTracking().IgnoreAutoIncludes().Where(d => wanted.Contains(d.Id)).ToListAsync(ct);
        List<DiagnosisCategory> all = await db.Categories.AsNoTracking().ToListAsync(ct);
        var byId = all.ToDictionary(c => c.Id);

        bool Effective(Guid? id)
        {
            for (int guard = 0; id is { } current && guard < 10; guard++)
            {
                if (!byId.TryGetValue(current, out DiagnosisCategory? c) || !c.IsActive)
                {
                    return false;
                }

                id = c.ParentId;
            }

            return true;
        }

        List<DefinitionSummary> found =
        [
            .. all.Where(c => wanted.Contains(c.Id)).Select(c => new DefinitionSummary(
                c.Id, DiagnosisDefinitions.Category, c.Code, c.NameAr, c.NameEn, c.ParentId, c.Sequence, c.IsActive, Effective(c.Id))),
            .. diagnoses.Select(d => new DefinitionSummary(
                d.Id, DiagnosisDefinitions.Diagnosis, d.Code, d.NameAr, d.NameEn, d.CategoryId, d.Sequence, d.Status == DiagnosisStatus.Active,
                d.Status == DiagnosisStatus.Active && Effective(d.CategoryId))),
        ];
        return found;
    }
}
