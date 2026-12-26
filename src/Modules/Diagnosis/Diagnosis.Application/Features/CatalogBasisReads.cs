using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features;

/// <summary>The one place that says what counts when the catalog is asked what it offers a student and which specializations
/// they require.</summary>
internal sealed class CatalogBasisReads(DiagnosisDbContext db) : ICatalogBasisDirectory
{
    public async Task<CatalogBasis> OfAsync(Guid studentId, CancellationToken ct) => (await GetAsync([studentId], ct))[studentId];

    /// <summary>One for each of the students; an empty one when nothing counts.</summary>
    public async Task<IReadOnlyDictionary<Guid, CatalogBasis>> GetAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        ILookup<Guid, Guid> medical = (await db.MedicalDiagnoses.AsNoTracking()
            .Where(d => studentIds.Contains(d.StudentId) && d.State == MedicalDiagnosisState.Current)
            .Select(d => new { d.StudentId, d.DiagnosisId }).Distinct().ToListAsync(ct)).ToLookup(d => d.StudentId, d => d.DiagnosisId);
        Dictionary<Guid, Guid?> approved = await db.LatestApprovedDiagnoses.Where(d => studentIds.Contains(d.StudentId))
            .Select(d => new { d.StudentId, d.CategoryId }).ToDictionaryAsync(d => d.StudentId, d => d.CategoryId, ct);
        return studentIds.Distinct().ToDictionary(id => id, id => new CatalogBasis([.. medical[id]], approved.GetValueOrDefault(id)));
    }

    /// <summary>Those of the students for whom something counts.</summary>
    public Task<List<Guid>> StudentsAsync(IReadOnlyCollection<Guid> among, CancellationToken ct) =>
        db.MedicalDiagnoses.Where(d => d.State == MedicalDiagnosisState.Current).Select(d => d.StudentId)
            .Union(db.EducationalDiagnoses.Where(d => d.State == EducationalDiagnosisState.Approved).Select(d => d.StudentId))
            .Where(id => among.Contains(id)).ToListAsync(ct);
}
