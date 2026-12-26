using BuildingBlocks.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure;

/// <summary>The catalog entries on student records, so the catalog does not delete them. The medical diagnoses are counted in
/// either state, and their category by itself: the catalog can move a diagnosis to another one, and the record keeps the
/// first. The category of an approved educational diagnosis is counted the same way. The sections are counted once each, also for an item or tool that was removed from them.</summary>
internal sealed class DiagnosisUsageProvider(DiagnosisDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
    [
        new("diagnosis.medical_diagnoses", await db.MedicalDiagnoses.CountAsync(d => d.DiagnosisId == definitionId || d.CategoryId == definitionId, ct)),

        new("diagnosis.educational_diagnoses", await db.EducationalDiagnoses.CountAsync(d => d.CategoryId == definitionId, ct)),

        // An entry is of one kind, so at most one of the four counts anything.
        new("diagnosis.sections",
            await db.Sections.CountAsync(s => s.DisciplineId == definitionId, ct)
            + await db.SectionItems.Where(i => i.SkillItemId == definitionId || i.SkillAreaId == definitionId).Select(i => i.SectionId).Distinct().CountAsync(ct)
            + await db.ToolResults.Where(t => t.ToolId == definitionId).Select(t => t.SectionId).Distinct().CountAsync(ct)
            + await db.SectionChecklists.CountAsync(c => c.ChecklistId == definitionId, ct)),
    ];
}
