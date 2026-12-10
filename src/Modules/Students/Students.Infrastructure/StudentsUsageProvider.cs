using BuildingBlocks.Definitions;
using Microsoft.EntityFrameworkCore;
using Students.Infrastructure.Persistence;

namespace Students.Infrastructure;

/// <summary>Grades and programmes that enrolments use, so Education answers "in use" before removing them.</summary>
internal sealed class StudentsUsageProvider(StudentsDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
    [
        new("students.enrolments", await db.Enrolments.CountAsync(e => e.GradeId == definitionId || e.ProgramId == definitionId, ct)),
    ];
}
