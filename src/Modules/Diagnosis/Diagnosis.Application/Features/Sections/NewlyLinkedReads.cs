using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.Sections;

/// <summary>What the medical diagnoses that came after an educational diagnosis started bring to it. For a re-diagnosis they are
/// those that came after the approval of the diagnosis it started from.</summary>
internal sealed class NewlyLinkedReads(DiagnosisDbContext db, OfferReads offer)
{
    /// <summary>Null when there is nothing to add.</summary>
    public async Task<NewlyLinked?> OfAsync(EducationalDiagnosis diagnosis, CancellationToken ct)
    {
        List<MedicalDiagnosis> late = await LateOf(diagnosis).OrderBy(d => d.EnteredAt).ThenBy(d => d.Id).ToListAsync(ct);
        if (late.Count == 0)
        {
            return null;
        }

        List<DiagnosisSection> sections = await db.Sections.AsNoTracking().Include(s => s.Items.Where(i => i.RemovedAt == null))
            .Where(s => s.EducationalDiagnosisId == diagnosis.Id).OrderBy(s => s.PickedAt).ThenBy(s => s.Id).ToListAsync(ct);
        Guid[] diagnosisIds = [.. late.Select(d => d.DiagnosisId).Distinct()];
        ILookup<Guid, PickedSkillItem> items = await offer.LinkedItemsAsync(diagnosisIds, ct);
        CatalogName[] disciplines =
        [
            .. (await offer.LinkedDisciplinesAsync(diagnosisIds, ct)).Where(d => sections.All(s => s.DisciplineId != d.Id))
                .Select(d => SectionReads.NameOf(OfferReads.NameOf(d))),
        ];
        NewlyLinkedSection[] withItems =
        [
            .. sections.Select(s => new NewlyLinkedSection(
                s.Id, SectionReads.DisciplineOf(s), s.State.ToString(),
                [
                    .. items[s.DisciplineId].Where(i => s.CurrentItems.All(there => there.SkillItemId != i.Id))
                        .Select(i => new SectionItemOption(i.Id, i.NameAr, i.NameEn, i.Type.ToString(), SectionReads.NameOf(i.SkillArea))),
                ])).Where(s => s.Items.Count > 0),
        ];
        return disciplines.Length == 0 && withItems.Length == 0 ? null : new NewlyLinked(
            [
                .. late.Select(d => new NewlyLinkedMedicalDiagnosis(
                    d.Id, new CatalogName(d.DiagnosisId, d.DiagnosisCode, d.DiagnosisNameAr, d.DiagnosisNameEn), d.EnteredAt)),
            ],
            disciplines, withItems);
    }

    /// <summary>Whether each of these skill items is one that such a medical diagnosis brings to a section of the discipline.</summary>
    public async Task<bool> AreAllAsync(EducationalDiagnosis diagnosis, Guid disciplineId, IEnumerable<Guid> skillItemIds, CancellationToken ct)
    {
        List<Guid> diagnosisIds = await LateOf(diagnosis).Select(d => d.DiagnosisId).Distinct().ToListAsync(ct);
        return diagnosisIds.Count > 0
            && (await offer.LinkedItemsAsync(diagnosisIds, ct))[disciplineId].Select(i => i.Id).ToHashSet().IsSupersetOf(skillItemIds);
    }

    private IQueryable<MedicalDiagnosis> LateOf(EducationalDiagnosis diagnosis) => db.MedicalDiagnoses.AsNoTracking()
        .Where(d => d.StudentId == diagnosis.StudentId && d.State == MedicalDiagnosisState.Current
            && d.EnteredAt > (db.EducationalDiagnoses.Where(p => p.Id == diagnosis.PreviousDiagnosisId).Select(p => p.ApprovedAt).FirstOrDefault()
                ?? diagnosis.StartedAt));
}