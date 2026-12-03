using BuildingBlocks.Definitions;
using Education.Contracts;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Education.Infrastructure;

/// <summary>References to definitions (Education's own and Catalog's) from Education's tables (FR-DEF-04/07): grades
/// of a stage, program and group link rows, grade subjects, offerings and groups. Kinds keep the engine's names
/// (<c>education.grade</c>, <c>education.program.domains</c>) so the screens translate them as before.</summary>
internal sealed class EducationUsageProvider(EducationDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default)
    {
        Guid id = definitionId;
        return
        [
            new("education.grade", await db.Grades.CountAsync(g => g.StageId == id, ct)),
            new("education.program.stages", await db.ProgramStages.CountAsync(l => l.StageId == id, ct)),
            new("education.program.grades", await db.ProgramGrades.CountAsync(l => l.GradeId == id, ct)),
            new("education.program.subjects", await db.ProgramSubjects.CountAsync(l => l.SubjectId == id, ct)),
            new("education.program.domains", await db.ProgramDomains.CountAsync(l => l.DomainId == id, ct)),
            new("education.program.specializations", await db.ProgramSpecializations.CountAsync(l => l.SpecializationId == id, ct)),
            new("education.group.domains", await db.GroupDomains.CountAsync(l => l.DomainId == id, ct)),
            new("education.grade_subjects", await db.GradeSubjects.CountAsync(g => g.IsActive && (g.GradeId == id || g.SubjectId == id || g.ProgramId == id), ct)),
            new("education.offerings", await db.Offerings.CountAsync(o => o.DefinitionId == id && o.Status != SelectionStatus.Discontinued, ct)),
            new("education.groups", await db.Groups.CountAsync(g => g.ProgramId == id || g.StageId == id || g.GradeId == id, ct)),
            new("education.teachers", await db.TeacherSubjects.CountAsync(t => t.SubjectId == id, ct)
                + await db.TeacherGrades.CountAsync(t => t.GradeId == id, ct)
                + await db.TeacherSpecializations.CountAsync(t => t.SpecializationId == id, ct)),
            new("education.assignments", await db.TeachingAssignments.CountAsync(a => a.GradeId == id || a.SubjectId == id, ct)),
        ];
    }
}

internal sealed class EducationDirectory(EducationDbContext db) : IEducationDirectory
{
    public async Task<bool> IsOfferedAsync(Guid branchId, string kind, Guid definitionId, Guid? academicYearId, CancellationToken ct = default) =>
        Enum.TryParse(kind, true, out OfferingKind k)
        && await db.Offerings.AsNoTracking().AnyAsync(o => o.BranchId == branchId && o.Kind == k && o.DefinitionId == definitionId
            && o.Status != SelectionStatus.Discontinued && (o.AcademicYearId == null || o.AcademicYearId == academicYearId), ct);

    public async Task<bool> IsYearOpenAsync(Guid branchId, Guid academicYearId, CancellationToken ct = default) =>
        await db.BranchYears.AsNoTracking().Where(b => b.BranchId == branchId && b.AcademicYearId == academicYearId)
            .Select(b => (BranchYearStatus?)b.Status).FirstOrDefaultAsync(ct) is not BranchYearStatus.Closed
        && await db.AcademicYears.AsNoTracking().AnyAsync(y => y.Id == academicYearId && (y.Status == AcademicYearStatus.Planned || y.Status == AcademicYearStatus.Active), ct);

    public Task<Guid?> GetCurrentYearAsync(Guid branchId, CancellationToken ct = default) =>
        db.BranchYears.AsNoTracking().Where(b => b.BranchId == branchId && b.Status == BranchYearStatus.Current)
            .Select(b => (Guid?)b.AcademicYearId).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<GroupSummary>> GetGroupsAsync(IEnumerable<Guid> groupIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. groupIds.Distinct()];
        List<Group> rows = await db.Groups.AsNoTracking().Where(g => ids.Contains(g.Id)).ToListAsync(ct);
        return
        [
            .. rows.Select(g => new GroupSummary(g.Id, g.BranchId, g.AcademicYearId, g.Code, g.NameAr, g.NameEn, g.Status.ToString(), g.Capacity)),
        ];
    }

    public async Task<IReadOnlyList<FacilitySummary>> GetFacilitiesAsync(Guid branchId, CancellationToken ct = default) =>
        await db.Facilities.AsNoTracking().Where(f => f.BranchId == branchId).OrderBy(f => f.Code)
            .Select(f => new FacilitySummary(f.Id, f.BranchId, f.Code, f.NameAr, f.NameEn, f.Status.ToString(), f.Capacity)).ToListAsync(ct);

    public async Task<IReadOnlyList<GradeSubjectSummary>> GetGradeSubjectsAsync(Guid gradeId, Guid? programId, DateOnly date, CancellationToken ct = default)
    {
        var rows = await (
            from g in db.GradeSubjects.AsNoTracking()
            join p in db.GradeSubjectPeriods.AsNoTracking() on g.Id equals p.GradeSubjectId
            join s in db.AcademicTerms.AsNoTracking() on p.StartTermId equals s.Id into starts
            from s in starts.DefaultIfEmpty()
            join e in db.AcademicTerms.AsNoTracking() on p.EndTermId equals e.Id into ends
            from e in ends.DefaultIfEmpty()
            where g.GradeId == gradeId && g.ProgramId == programId
                && (p.StartTermId == null || s.StartDate <= date)
                && (p.EndTermId == null || e.StartDate > date)
            select new { g.Id, g.GradeId, g.SubjectId, g.ProgramId, p.Requirement }).ToListAsync(ct);
        return [.. rows.Select(r => new GradeSubjectSummary(r.Id, r.GradeId, r.SubjectId, r.ProgramId, r.Requirement.ToString()))];
    }
}
