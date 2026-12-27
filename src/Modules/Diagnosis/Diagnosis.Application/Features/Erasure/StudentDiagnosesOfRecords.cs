using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts.Erasure;

namespace Diagnosis.Application.Features.Erasure;

/// <summary>The medical diagnoses that still apply.</summary>
internal sealed class StudentDiagnosesOfRecords(DiagnosisDbContext db) : IStudentDiagnoses
{
    public async Task<IReadOnlyDictionary<Guid, StudentDiagnoses>> GetAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default) =>
        (await db.MedicalDiagnoses.Where(d => studentIds.Contains(d.StudentId) && d.State == MedicalDiagnosisState.Current)
            .Select(d => new { d.StudentId, d.DiagnosisId, d.CategoryId }).ToListAsync(ct))
        .GroupBy(d => d.StudentId)
        .ToDictionary(g => g.Key, g => new StudentDiagnoses(g.Select(d => d.DiagnosisId).ToHashSet(), g.Select(d => d.CategoryId).ToHashSet()));
}
