using BuildingBlocks.Definitions;
using BuildingBlocks.Persistence;
using Education.Contracts;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Education.Infrastructure;

/// <summary>References to definitions (Education's own and Catalog's) from Education's tables (FR-DEF-04/07): grades
/// of a stage, program and group link rows, grade subjects and groups. Kinds keep the engine's names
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
    public Task<bool> IsYearOpenAsync(Guid academicYearId, CancellationToken ct = default) =>
        db.AcademicYears.AsNoTracking().AnyAsync(y => y.Id == academicYearId && (y.Status == AcademicYearStatus.Planned || y.Status == AcademicYearStatus.Active), ct);

    public async Task<bool> KeepYearAsync(Guid academicYearId, CancellationToken ct = default)
    {
        // The lock lasts as long as the command's transaction. Every context of a request shares the connection that has it
        // (ScopedDbConnection); this one joins the transaction by itself only when it saves, and here it only reads.
        await AmbientTransactions.EnlistAsync(db, ct);
        await db.KeepYearAsync(academicYearId, ct);
        return await IsYearOpenAsync(academicYearId, ct);
    }

    public Task<Guid?> GetCurrentYearAsync(CancellationToken ct = default) => CurrentYear.GetAsync(db, ct);

    public async Task<IReadOnlyList<AcademicYearSummary>> GetYearsAsync(IEnumerable<Guid> academicYearIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. academicYearIds.Distinct()];
        return [.. (await db.AcademicYears.AsNoTracking().Where(y => ids.Contains(y.Id)).ToListAsync(ct))
            .Select(y => new AcademicYearSummary(y.Id, y.NameAr, y.NameEn, y.StartDate, y.EndDate, y.Status.ToString()))];
    }

    public async Task<IReadOnlyList<GroupSummary>> GetGroupsAsync(IEnumerable<Guid> groupIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. groupIds.Distinct()];
        List<Group> rows = await db.Groups.AsNoTracking().Where(g => ids.Contains(g.Id)).ToListAsync(ct);
        return
        [
            .. rows.Select(ToSummary),
        ];
    }

    public async Task<IReadOnlyList<GroupSummary>> GetGroupsByBranchAsync(Guid branchId, Guid academicYearId, CancellationToken ct = default) =>
        [.. (await db.Groups.AsNoTracking().Where(g => g.BranchId == branchId && g.AcademicYearId == academicYearId).OrderBy(g => g.Code).ToListAsync(ct)).Select(ToSummary)];

    public async Task<IReadOnlyList<TermSummary>> GetTermsAsync(Guid academicYearId, CancellationToken ct = default) =>
        [.. (await db.AcademicTerms.AsNoTracking().Where(t => t.AcademicYearId == academicYearId && t.Kind == TermKind.Regular)
            .OrderBy(t => t.Sequence).ToListAsync(ct)).Select(ToSummary)];

    public async Task<IReadOnlyList<TermSummary>> GetTermsByIdAsync(IEnumerable<Guid> termIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. termIds.Distinct()];
        return [.. (await db.AcademicTerms.AsNoTracking().Where(t => ids.Contains(t.Id)).ToListAsync(ct)).Select(ToSummary)];
    }

    public async Task<IReadOnlyList<TermSummary>> GetTermsBegunByAsync(DateOnly day, CancellationToken ct = default) =>
        [.. (await db.AcademicTerms.AsNoTracking()
            .Where(t => t.Kind == TermKind.Regular && t.StartDate <= day
                && db.AcademicYears.Any(y => y.Id == t.AcademicYearId && y.Status != AcademicYearStatus.Planned))
            .OrderBy(t => t.StartDate).ThenBy(t => t.Sequence).ToListAsync(ct)).Select(ToSummary)];

    public async Task<IReadOnlyList<StructureSummary>> GetGradesAsync(IEnumerable<Guid> gradeIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. gradeIds.Distinct()];
        return [.. (await db.Grades.AsNoTracking().Where(g => ids.Contains(g.Id))
                .Join(db.Stages, g => g.StageId, s => s.Id, (g, s) => new { Grade = g, Stage = s.Sequence })
                .OrderBy(g => g.Stage).ThenBy(g => g.Grade.StageId).ThenBy(g => g.Grade.Sequence).ThenBy(g => g.Grade.Id).Select(g => g.Grade).ToListAsync(ct))
            .Select(g => new StructureSummary(g.Id, g.Code, g.NameAr, g.NameEn, g.IsActive))];
    }

    public async Task<IReadOnlyDictionary<Guid, Guid>> GetStagesOfGradesAsync(IEnumerable<Guid> gradeIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. gradeIds.Distinct()];
        return await db.Grades.Where(g => ids.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.StageId, ct);
    }

    public async Task<IReadOnlyList<ProgramSummary>> GetProgramsAsync(IEnumerable<Guid> programIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. programIds.Distinct()];
        List<Domain.Structure.Program> programs = await db.Programs.AsNoTracking().Where(p => ids.Contains(p.Id))
            .OrderBy(p => p.Sequence).ThenBy(p => p.Id).ToListAsync(ct);
        List<Domain.Structure.ProgramGrade> grades = await db.ProgramGrades.AsNoTracking().Where(l => ids.Contains(l.ProgramId)).ToListAsync(ct);
        return [.. programs.Select(p => new ProgramSummary(p.Id, p.Code, p.NameAr, p.NameEn, p.IsActive,
            [.. grades.Where(l => l.ProgramId == p.Id).Select(l => l.GradeId)]))];
    }

    private static GroupSummary ToSummary(Group g) =>
        new(g.Id, g.BranchId, g.AcademicYearId, g.Code, g.NameAr, g.NameEn, g.Status.ToString(), g.Capacity, g.GradeId, g.ProgramId);

    private static TermSummary ToSummary(AcademicTerm t) =>
        new(t.Id, t.AcademicYearId, t.Sequence, t.NameAr, t.NameEn, t.StartDate, t.EndDate, t.Status.ToString());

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

    public async Task<IReadOnlyList<GradeSubjectPeriodSummary>> GetGradeSubjectPeriodsAsync(IEnumerable<Guid> gradeIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. gradeIds.Distinct()];
        var rows = await (
            from g in db.GradeSubjects.AsNoTracking()
            join p in db.GradeSubjectPeriods.AsNoTracking() on g.Id equals p.GradeSubjectId
            join s in db.AcademicTerms.AsNoTracking() on p.StartTermId equals s.Id into starts
            from s in starts.DefaultIfEmpty()
            join e in db.AcademicTerms.AsNoTracking() on p.EndTermId equals e.Id into ends
            from e in ends.DefaultIfEmpty()
            where ids.Contains(g.GradeId)
            select new
            {
                g.Id, g.GradeId, g.SubjectId, g.ProgramId, p.Requirement,
                From = p.StartTermId == null ? (DateOnly?)null : s.StartDate,
                Until = p.EndTermId == null ? (DateOnly?)null : e.StartDate,
            }).ToListAsync(ct);
        return [.. rows.Select(r => new GradeSubjectPeriodSummary(r.Id, r.GradeId, r.SubjectId, r.ProgramId, r.Requirement.ToString(), r.From, r.Until))];
    }

    public Task<IReadOnlyList<Contracts.Operations.GradeSubjectScale>> GetSubjectScalesAsync(IEnumerable<Guid> gradeSubjectIds, Guid? programId, CancellationToken ct = default) =>
        Structure.SubjectScales.LoadAsync(db, gradeSubjectIds, programId, ct);
}

internal sealed class BranchCalendar(EducationDbContext db) : IBranchCalendar
{
    public async Task<BranchCalendarDay> GetDayAsync(Guid branchId, DateOnly date, CancellationToken ct = default) =>
        (await GetDaysAsync(branchId, date, date, ct)).Single();

    public async Task<IReadOnlyList<BranchCalendarDay>> GetDaysAsync(Guid branchId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        BranchCalendarSettings settings = await db.BranchCalendarSettings.AsNoTracking().FirstOrDefaultAsync(s => s.BranchId == branchId, ct)
            ?? BranchCalendarSettings.Default(branchId);
        List<DayOff> daysOff = await db.DaysOff.AsNoTracking()
            .Where(d => d.BranchId == branchId && d.StartDate <= to && d.EndDate >= from).ToListAsync(ct);
        return
        [
            .. Enumerable.Range(0, Math.Max(0, to.DayNumber - from.DayNumber + 1)).Select(from.AddDays)
                .Select(date => (Date: date, Off: daysOff.FirstOrDefault(d => d.StartDate <= date && d.EndDate >= date)))
                .Select(d => new BranchCalendarDay(d.Date, settings.SchoolDays.Contains(d.Date.DayOfWeek), d.Off?.NameAr, d.Off?.NameEn, settings.SchoolDayMinutes)
                {
                    DayOffId = d.Off?.Id,
                    DayOffSince = d.Off?.SinceOn(d.Date),
                }),
        ];
    }
}

/// <summary>The current academic year of every branch: the one active year (one calendar, A10).</summary>
internal static class CurrentYear
{
    public static Task<Guid?> GetAsync(EducationDbContext db, CancellationToken ct) =>
        db.AcademicYears.AsNoTracking().Where(y => y.Status == AcademicYearStatus.Active)
            .Select(y => (Guid?)y.Id).FirstOrDefaultAsync(ct);
}
