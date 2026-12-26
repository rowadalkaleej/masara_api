using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.GuardianView;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features;

/// <summary>What the changes of an educational diagnosis and of its sections share. The state of the diagnosis follows from
/// its sections, which are rows of their own, so every such change locks the row of the diagnosis first.</summary>
internal static class DiagnosisRows
{
    /// <summary>A row lock, held by the command's transaction.</summary>
    public static Task LockDiagnosisAsync(this DiagnosisDbContext db, Guid id, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM diagnosis.educational_diagnoses WHERE \"Id\" = {id} FOR UPDATE", ct);

    public static Task LockMedicalDiagnosisAsync(this DiagnosisDbContext db, Guid id, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM diagnosis.medical_diagnoses WHERE \"Id\" = {id} FOR UPDATE", ct);

    // The client holds the version of a whole diagnosis or section, and a part of it can be a row of its own. Writing the main
    // row with nothing changed in it gives it a new version, and no audit entry.

    public static async Task RenewVersionAsync(this DiagnosisDbContext db, EducationalDiagnosis diagnosis, CancellationToken ct)
    {
        await db.EducationalDiagnoses.Where(d => d.Id == diagnosis.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.StudentId, d => d.StudentId), ct);
        await db.Entry(diagnosis).ReloadAsync(ct);
    }

    public static async Task RenewVersionAsync(this DiagnosisDbContext db, ParentItemsRequest request, CancellationToken ct)
    {
        await db.ParentItemsRequests.Where(r => r.EducationalDiagnosisId == request.EducationalDiagnosisId)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.ChosenBy, r => r.ChosenBy), ct);
        await db.Entry(request).ReloadAsync(ct);
    }

    public static async Task RenewVersionAsync(this DiagnosisDbContext db, DiagnosisSection section, CancellationToken ct)
    {
        await db.Sections.Where(s => s.Id == section.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.DisciplineId, s => s.DisciplineId), ct);
        await db.Entry(section).ReloadAsync(ct);
    }
}
