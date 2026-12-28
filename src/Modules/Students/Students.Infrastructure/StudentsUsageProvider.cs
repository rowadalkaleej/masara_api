using BuildingBlocks.Definitions;
using Microsoft.EntityFrameworkCore;
using Students.Infrastructure.Persistence;

namespace Students.Infrastructure;

/// <summary>The entries that enrolments and the anonymous rows of erased students use, so that Education and Catalog answer "in use" before removing them.</summary>
internal sealed class StudentsUsageProvider(StudentsDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
    [
        new("students.enrolments", await db.Enrolments.CountAsync(e => e.GradeId == definitionId || e.ProgramId == definitionId, ct)),
        new("students.anonymous_students",
            await db.AnonymousStudents.CountAsync(s => s.DiagnosisIds.Contains(definitionId) || s.CategoryIds.Contains(definitionId), ct)
            + await db.AnonymousEnrolments.CountAsync(e => e.GradeId == definitionId || e.StageId == definitionId || e.ProgramId == definitionId, ct)
            + await db.AnonymousMarks.CountAsync(m => m.SubjectId == definitionId, ct)),
    ];
}
