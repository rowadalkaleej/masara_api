using BuildingBlocks.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure;

/// <summary>The medical diagnoses and categories on student records, in either state, so the catalog does not delete them. The
/// category is counted by itself: the catalog can move a diagnosis to another one, and the record keeps the first.</summary>
internal sealed class DiagnosisUsageProvider(DiagnosisDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
    [
        new("diagnosis.medical_diagnoses", await db.MedicalDiagnoses.CountAsync(d => d.DiagnosisId == definitionId || d.CategoryId == definitionId, ct)),
    ];
}
