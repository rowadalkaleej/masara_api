using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Students.Infrastructure.Persistence;

namespace Students.Infrastructure;

/// <summary>Whether an enrolment starts or ends in a term, or a mark or mastery level belongs to it, so Education keeps the
/// term.</summary>
internal sealed class StudentsTermUsage(StudentsDbContext db) : ITermUsage
{
    public async Task<bool> IsUsedAsync(Guid termId, CancellationToken ct = default) =>
        await db.Enrolments.AnyAsync(e => e.StartTermId == termId || e.EndTermId == termId, ct)
        || await db.Scores.AnyAsync(s => s.TermId == termId, ct)
        || await db.TermLevels.AnyAsync(l => l.TermId == termId, ct);
}
