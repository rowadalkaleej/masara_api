using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features;

/// <summary>What the catalog is asked with for one student.</summary>
/// <param name="DiagnosisIds">The Current medical diagnoses, each once.</param>
/// <param name="CategoryId">Of the latest approved educational diagnosis.</param>
internal sealed record CatalogBasis(IReadOnlyList<Guid> DiagnosisIds, Guid? CategoryId);

/// <summary>The one place that says what counts when the catalog is asked what it offers a student and which specializations
/// they require.</summary>
internal sealed class CatalogBasisReads(DiagnosisDbContext db)
{
    public async Task<CatalogBasis> OfAsync(Guid studentId, CancellationToken ct) => (await OfAsync([studentId], ct))[studentId];

    /// <summary>One for each of the students; an empty one when nothing counts.</summary>
    public async Task<IReadOnlyDictionary<Guid, CatalogBasis>> OfAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        ILookup<Guid, Guid> medical = (await db.MedicalDiagnoses.AsNoTracking()
            .Where(d => studentIds.Contains(d.StudentId) && d.State == MedicalDiagnosisState.Current)
            .Select(d => new { d.StudentId, d.DiagnosisId }).Distinct().ToListAsync(ct)).ToLookup(d => d.StudentId, d => d.DiagnosisId);
        var approved = (await db.EducationalDiagnoses.AsNoTracking()
            .Where(d => studentIds.Contains(d.StudentId) && d.State == EducationalDiagnosisState.Approved)
            .Select(d => new { d.StudentId, d.Id, d.ApprovedAt, d.CategoryId }).ToListAsync(ct))
            .GroupBy(d => d.StudentId).ToDictionary(g => g.Key, g => g.OrderBy(d => d.ApprovedAt).ThenBy(d => d.Id).Last().CategoryId);
        return studentIds.Distinct().ToDictionary(id => id, id => new CatalogBasis([.. medical[id]], approved.GetValueOrDefault(id)));
    }

    /// <summary>Those of the students for whom something counts.</summary>
    public Task<List<Guid>> StudentsAsync(IReadOnlyCollection<Guid> among, CancellationToken ct) =>
        db.MedicalDiagnoses.Where(d => d.State == MedicalDiagnosisState.Current).Select(d => d.StudentId)
            .Union(db.EducationalDiagnoses.Where(d => d.State == EducationalDiagnosisState.Approved).Select(d => d.StudentId))
            .Where(id => among.Contains(id)).ToListAsync(ct);
}
