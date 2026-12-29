using Diagnosis.Contracts.SupervisorWork;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Referrals;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features;

internal sealed class SpecialEducationStudents(DiagnosisDbContext db) : ISpecialEducationStudents
{
    public async Task<IReadOnlySet<Guid>> WhichAreAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default) =>
        (await db.Referrals.Where(r => r.State == ReferralState.Submitted).Select(r => r.StudentId)
            .Union(db.OpenEducationalDiagnoses.Select(d => d.StudentId))
            .Union(db.LatestApprovedDiagnoses
                .Where(d => d.Outcome == nameof(EligibilityOutcome.Eligible) || d.Outcome == nameof(EligibilityOutcome.UnderObservation)).Select(d => d.StudentId))
            .Where(id => studentIds.Contains(id)).ToListAsync(ct)).ToHashSet();
}
