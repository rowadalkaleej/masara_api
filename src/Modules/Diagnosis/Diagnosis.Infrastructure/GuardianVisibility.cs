using Diagnosis.Contracts.GuardianView;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure;

internal sealed class GuardianVisibility(DiagnosisDbContext db) : IGuardianVisibility
{
    public async Task<IReadOnlySet<Guid>> GetShownAsync(IReadOnlyCollection<Guid> partIds, CancellationToken ct = default) =>
        (await db.ShownMedicalDiagnoses().Select(d => d.Id)
            .Concat(db.ShownMedicalFiles().Select(f => f.Id))
            .Concat(db.ShownEducationalDiagnoses().Select(d => d.Id))
            .Concat(db.ShownSections().Select(s => s.Id))
            .Where(id => partIds.Contains(id)).ToListAsync(ct)).ToHashSet();

    public async Task<bool> IsHiddenAsync(Guid educationalDiagnosisId, CancellationToken ct = default) =>
        (await db.HiddenAsync([educationalDiagnosisId], ct)).Count > 0;

    public Task<bool> AreQuestionsAskedAsync(Guid educationalDiagnosisId, CancellationToken ct = default) =>
        db.AskedItems().AnyAsync(i => i.EducationalDiagnosisId == educationalDiagnosisId, ct);
}
