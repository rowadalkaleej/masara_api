using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Students.Infrastructure.Persistence;

namespace Students.Infrastructure;

/// <summary>Which components of a grade subject have marks, so Education locks the scale (review fix).</summary>
internal sealed class StudentsGradeSubjectMarks(StudentsDbContext db) : IGradeSubjectMarks
{
    public async Task<GradeSubjectMarkUsage> GetAsync(Guid gradeSubjectId, CancellationToken ct = default)
    {
        List<Guid> components = await db.Scores.AsNoTracking().Where(s => s.GradeSubjectId == gradeSubjectId)
            .Select(s => s.ComponentId).Distinct().ToListAsync(ct);
        bool levels = components.Count == 0 && await db.TermLevels.AsNoTracking().AnyAsync(l => l.GradeSubjectId == gradeSubjectId, ct);
        return new GradeSubjectMarkUsage(components.ToHashSet(), components.Count > 0 || levels);
    }
}
