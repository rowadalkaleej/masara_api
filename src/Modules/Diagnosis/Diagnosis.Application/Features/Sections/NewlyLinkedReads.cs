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
/// those that came after the start of the diagnosis before it, because one that came while that was open may not be in it.</summary>
internal sealed class NewlyLinkedReads(DiagnosisDbContext db, OfferReads offer)
{
    /// <summary>Null when there is nothing to add.</summary>
    public async Task<NewlyLinked?> OfAsync(EducationalDiagnosis diagnosis, CancellationToken ct)
    {
        (IReadOnlyList<NewlyLinkedMedicalDiagnosis> late, IReadOnlyList<Guid> known) = await RecordsOfAsync(diagnosis, ct);
        if (late.Count == 0)
        {
            return null;
        }

        var sections = await db.Sections.AsNoTracking().Where(s => s.EducationalDiagnosisId == diagnosis.Id).OrderBy(s => s.PickedAt).ThenBy(s => s.Id)
            .Select(s => new
            {
                s.Id,
                Discipline = new CatalogName(s.DisciplineId, s.DisciplineCode, s.DisciplineNameAr, s.DisciplineNameEn),
                s.State,
                SkillItemIds = s.Items.Where(i => i.RemovedAt == null).Select(i => i.SkillItemId).ToList(),
            }).ToListAsync(ct);
        ILookup<Guid, PickedSkillItem> items = await ItemsAsync(late, known, ct);
        CatalogName[] disciplines =
        [
            .. (await offer.LinkedDisciplinesAsync(DiagnosesOf(late), ct))
                .ExceptBy((await offer.LinkedDisciplinesAsync(known, ct)).Select(d => d.Id).Concat(sections.Select(s => s.Discipline.Id)), d => d.Id)
                .Select(d => SectionReads.NameOf(OfferReads.NameOf(d))),
        ];
        NewlyLinkedSection[] withItems =
        [
            .. sections.Select(s => new NewlyLinkedSection(
                s.Id, s.Discipline, s.State.ToString(),
                [
                    .. items[s.Discipline.Id].Where(i => !s.SkillItemIds.Contains(i.Id))
                        .Select(i => new SectionItemOption(i.Id, i.NameAr, i.NameEn, i.Type.ToString(), SectionReads.NameOf(i.SkillArea))),
                ])).Where(s => s.Items.Count > 0),
        ];
        return disciplines.Length == 0 && withItems.Length == 0 ? null : new NewlyLinked(late, disciplines, withItems);
    }

    /// <summary>Whether each of these skill items is one that such a medical diagnosis brings to a section of the discipline.</summary>
    public async Task<bool> AreAllAsync(EducationalDiagnosis diagnosis, Guid disciplineId, IEnumerable<Guid> skillItemIds, CancellationToken ct)
    {
        (IReadOnlyList<NewlyLinkedMedicalDiagnosis> late, IReadOnlyList<Guid> known) = await RecordsOfAsync(diagnosis, ct);
        return late.Count > 0 && (await ItemsAsync(late, known, ct))[disciplineId].Select(i => i.Id).ToHashSet().IsSupersetOf(skillItemIds);
    }

    /// <summary>The Current records that came late, and the catalog's ids of the conditions the diagnosis knew when it started. A
    /// record that no longer applies since then was known too. A late record of a known condition brings nothing and is left
    /// out.</summary>
    private async Task<(IReadOnlyList<NewlyLinkedMedicalDiagnosis> Late, IReadOnlyList<Guid> Known)> RecordsOfAsync(
        EducationalDiagnosis diagnosis, CancellationToken ct)
    {
        DateTimeOffset start = diagnosis.PreviousDiagnosisId is { } previous
            ? await db.EducationalDiagnoses.Where(d => d.Id == previous).Select(d => d.StartedAt).SingleAsync(ct) : diagnosis.StartedAt;
        IQueryable<MedicalDiagnosis> records = db.MedicalDiagnoses.AsNoTracking().Where(d => d.StudentId == diagnosis.StudentId);
        List<Guid> known = await records.Where(d => d.EnteredAt <= start && (d.NoLongerAppliesAt == null || d.NoLongerAppliesAt > start))
            .Select(d => d.DiagnosisId).Distinct().ToListAsync(ct);
        List<NewlyLinkedMedicalDiagnosis> late = await records
            .Where(d => d.EnteredAt > start && d.State == MedicalDiagnosisState.Current && !known.Contains(d.DiagnosisId))
            .OrderBy(d => d.EnteredAt).ThenBy(d => d.Id)
            .Select(d => new NewlyLinkedMedicalDiagnosis(
                d.Id, new CatalogName(d.DiagnosisId, d.DiagnosisCode, d.DiagnosisNameAr, d.DiagnosisNameEn), d.EnteredAt))
            .ToListAsync(ct);
        return (late, known);
    }

    /// <summary>The skill items the late ones are linked to and no known one is, by their discipline.</summary>
    private async Task<ILookup<Guid, PickedSkillItem>> ItemsAsync(
        IReadOnlyList<NewlyLinkedMedicalDiagnosis> late, IReadOnlyList<Guid> known, CancellationToken ct)
    {
        HashSet<Guid> knownItems = [.. (await offer.LinkedItemsAsync(known, ct)).SelectMany(d => d).Select(i => i.Id)];
        return (await offer.LinkedItemsAsync(DiagnosesOf(late), ct)).SelectMany(d => d.Select(i => (Discipline: d.Key, Item: i)))
            .Where(i => !knownItems.Contains(i.Item.Id)).ToLookup(i => i.Discipline, i => i.Item);
    }

    private static Guid[] DiagnosesOf(IReadOnlyList<NewlyLinkedMedicalDiagnosis> late) => [.. late.Select(d => d.Diagnosis.Id).Distinct()];
}