using Education.Contracts.Operations;
using Education.Domain.Operations;
using Education.Domain.Structure;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Education.Infrastructure.Structure;

/// <summary>Reads grade-subject scales (students plan S15) with their effective layout (G4: subject, then
/// programme, then grade; term averages when none is set).</summary>
internal static class SubjectScales
{
    public static async Task<IReadOnlyList<GradeSubjectScale>> LoadAsync(EducationDbContext db, IEnumerable<Guid> gradeSubjectIds, Guid? programId, CancellationToken ct)
    {
        Guid[] ids = [.. gradeSubjectIds.Distinct()];
        List<GradeSubject> links = await db.GradeSubjects.AsNoTracking().Where(g => ids.Contains(g.Id)).ToListAsync(ct);
        if (links.Count == 0)
        {
            return [];
        }

        Guid[] subjectIds = [.. links.Select(l => l.SubjectId).Distinct()];
        Guid[] gradeIds = [.. links.Select(l => l.GradeId).Distinct()];
        Guid[] programIds = [.. links.Select(l => l.ProgramId ?? programId).OfType<Guid>().Distinct()];
        Dictionary<Guid, Subject> subjects = await db.Subjects.AsNoTracking().Where(s => subjectIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        Dictionary<Guid, ResultLayout?> gradeLayouts = await db.Grades.AsNoTracking().Where(g => gradeIds.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => g.ResultLayout, ct);
        Dictionary<Guid, ResultLayout?> programLayouts = await db.Programs.AsNoTracking().Where(p => programIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.ResultLayout, ct);
        ILookup<Guid, GradeSubjectComponent> components = (await db.GradeSubjectComponents.AsNoTracking()
            .Where(c => ids.Contains(c.GradeSubjectId)).OrderBy(c => c.Sequence).ToListAsync(ct)).ToLookup(c => c.GradeSubjectId);

        return [.. links.Select(l =>
        {
            Subject subject = subjects[l.SubjectId];
            ResultLayout effective = l.ResultLayout
                ?? ((l.ProgramId ?? programId) is { } p ? programLayouts.GetValueOrDefault(p) : null)
                ?? gradeLayouts.GetValueOrDefault(l.GradeId)
                ?? ResultLayout.TermAverages;
            return new GradeSubjectScale(l.Id, l.GradeId, l.SubjectId, l.ProgramId, subject.Code, subject.NameAr, subject.NameEn, subject.Sequence,
                l.MaxMark, l.PassMark, l.CreditHours, l.Weight, l.ResultLayout?.ToString(), effective.ToString(),
                [.. components[l.Id].Select(c => new ScaleComponent(c.Id, c.TermSequence, c.NameAr, c.NameEn, c.MaxMark, c.Sequence))], l.Version);
        }).OrderBy(s => s.SubjectSequence).ThenBy(s => s.SubjectCode)];
    }
}
