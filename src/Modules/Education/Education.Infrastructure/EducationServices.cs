using BuildingBlocks.Definitions;
using Education.Contracts;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Education.Infrastructure;

/// <summary>References to definitions from Education's own tables (FR-DEF-04/07): grade subjects, offerings, groups and
/// facilities. Group domains are link rows, counted by the engine's own provider.</summary>
internal sealed class EducationUsageProvider(EducationDbContext db) : IDefinitionUsageProvider
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default)
    {
        Guid id = definitionId;
        return
        [
            new("education.grade_subjects", await db.GradeSubjects.CountAsync(g => g.IsActive && (g.GradeId == id || g.SubjectId == id || g.ProgramId == id), ct)),
            new("education.offerings", await db.Offerings.CountAsync(o => o.DefinitionId == id && o.Status != SelectionStatus.Discontinued, ct)),
            new("education.groups", await db.Groups.CountAsync(g => g.GroupTypeId == id || g.ProgramId == id || g.StageId == id || g.GradeId == id, ct)),
            new("education.facilities", await db.Facilities.CountAsync(f => f.FacilityTypeId == id, ct)),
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
        Guid[] typeIds = [.. rows.Select(r => r.GroupTypeId).Distinct()];
        List<ReferenceDefinition> types = await db.Definitions.AsNoTracking().Where(d => typeIds.Contains(d.Id)).ToListAsync(ct);
        return
        [
            .. rows.Select(g => new GroupSummary(g.Id, g.BranchId, g.AcademicYearId, g.Code, g.NameAr, g.NameEn,
                types.FirstOrDefault(t => t.Id == g.GroupTypeId) is { } t && DefinitionAttributes.Parse(t.Attributes)["isPrimary"]?.GetValue<bool>() == true,
                g.Status.ToString(), g.Capacity)),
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
