using Diagnosis.Application.Features.Sections;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.EducationalDiagnoses;

internal sealed class ApprovedDiagnosisDirectory(DiagnosisDbContext db) : IApprovedDiagnosisDirectory
{
    public async Task<IReadOnlyList<ApprovedDiagnosis>> GetAsync(IReadOnlyCollection<Guid> educationalDiagnosisIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. educationalDiagnosisIds.Distinct()];
        List<EducationalDiagnosis> approved = await db.EducationalDiagnoses.AsNoTracking()
            .Where(d => ids.Contains(d.Id) && d.State == EducationalDiagnosisState.Approved).OrderBy(d => d.ApprovedAt).ThenBy(d => d.Id).ToListAsync(ct);
        if (approved.Count == 0)
        {
            return [];
        }

        ILookup<Guid, DiagnosisSection> sections =
            (await SectionReads.OfDiagnoses(db.Sections.AsNoTracking(), [.. approved.Select(d => d.Id)]).ToListAsync(ct)).ToLookup(s => s.EducationalDiagnosisId);
        return
        [
            .. approved.Select(d => new ApprovedDiagnosis(
                d.Id, d.StudentId, d.Purpose.ToString(), d.Outcome!, SectionReads.NameOf(d.Category!), d.Degree, d.ReviewDate, d.ApprovedAt!.Value,
                [.. sections[d.Id].Select(s => ToSection(s, s.Results(d.WeakPointLine, d.ApprovedAgeInMonths!.Value)))])),
        ];
    }

    public async Task<IReadOnlyList<LatestDiagnosis>> GetLatestAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. studentIds.Distinct()];
        Guid[] open = await db.OpenEducationalDiagnoses.Where(d => ids.Contains(d.StudentId)).Select(d => d.StudentId).ToArrayAsync(ct);
        var latest = await db.LatestApprovedDiagnoses.Where(d => ids.Contains(d.StudentId)).Select(d => new { d.StudentId, d.Id, d.Outcome }).ToListAsync(ct);
        return latest.ConvertAll(d => new LatestDiagnosis(d.StudentId, d.Id, d.Outcome!, open.Contains(d.StudentId)));
    }

    private static ApprovedSection ToSection(DiagnosisSection s, SectionResults results)
    {
        HashSet<Guid> weakPoints = [.. results.WeakPoints];
        HashSet<Guid> strengths = [.. results.Strengths];
        return new ApprovedSection(
            s.Id, SectionReads.DisciplineOf(s), s.SignedBy!.Value, s.Strengths, s.Needs,
            [
                .. s.CurrentItems.Select(i => new ApprovedItem(
                    i.SkillItemId, i.NameAr, i.NameEn, i.Type.ToString(), SectionReads.SkillAreaOf(i), SectionReads.UnitOf(i), i.Target, i.Direction?.ToString(),
                    i.Rating, i.Value, i.YesNo?.ToString(), i.ToSkillItem().Answer.Percentage is null ? null : s.SignedAt,
                    weakPoints.Contains(i.SkillItemId), strengths.Contains(i.SkillItemId), i.Decision?.Decision.ToString(), i.Decision?.Priority,
                    ChecklistOf(i, s))),
            ]);
    }

    private static ApprovedChecklist? ChecklistOf(SectionSkillItem item, DiagnosisSection section) =>
        item.Place?.ChecklistId is not Guid checklist ? null
            : new ApprovedChecklist(checklist, section.Checklists.Single(c => c.ChecklistId == checklist).VersionNumber);
}
