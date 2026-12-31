using BuildingBlocks.Persistence;
using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;
using Students.Contracts.Enrolments;
using Students.Domain;
using Students.Domain.Enrolments;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Enrolments;

/// <summary>The enrolment rules (students plan ST3) over Education's calendar and groups, read through its contracts.</summary>
internal sealed class EnrolmentReads(StudentsDbContext db, IEducationDirectory education, IBranchDirectory branches, TimeProvider clock)
{
    public Task<IReadOnlyList<TermSummary>> TermsAsync(Guid yearId, CancellationToken ct) => education.GetTermsAsync(yearId, ct);

    /// <summary>The term running today, else the next one, else the last.</summary>
    public TermSummary? CurrentTerm(IReadOnlyList<TermSummary> terms)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return terms.FirstOrDefault(t => t.EndDate >= today) ?? (terms.Count > 0 ? terms[^1] : null);
    }

    /// <summary>The current term of the current year, if any.</summary>
    public async Task<TermSummary?> CurrentTermAsync(CancellationToken ct) =>
        await education.GetCurrentYearAsync(ct) is { } year ? CurrentTerm(await TermsAsync(year, ct)) : null;

    /// <summary>See <see cref="IEducationDirectory.KeepYearAsync"/>.</summary>
    public Task<bool> KeepYearAsync(Guid yearId, CancellationToken ct) => education.KeepYearAsync(yearId, ct);

    /// <summary>Commands that can add an enrolment without changing the running one, enrolling and transferring, withdrawing, which asks whether another one is running, and
    /// the save of a year result, which hangs on the last one, run one after the other for one student from here on. Taken after <see cref="KeepYearAsync"/>, always in this
    /// order. Everything that the command decides on is read after this, the student too, because a tracked row stays as it was read first. An advisory lock: it holds no row,
    /// see <see cref="Students.StudentRows.LockStudentRowAsync"/>.</summary>
    public Task LockEnrolmentsOfAsync(Guid studentId, CancellationToken ct) => db.Database.LockAsync("students.enrolments", studentId, ct);

    /// <summary>For who changes one of these enrolments without <see cref="LockEnrolmentsOfAsync"/>, or saves something that hangs on them: none of their students is erased (<see cref="Students.StudentRows.LockStudentRowAsync"/>) before the end
    /// of the transaction, and whoever changes a student or their status does not wait. An erasure takes the student, then the marks and then the enrolments, and these commands
    /// go the other way round, so without this the two can wait for each other. Taken before anything of the students is written or decided on: whoever was erased meanwhile is then not found. Always in
    /// the same order, so that two commands never wait for each other. Whose an enrolment is never changes.</summary>
    public Task KeepStudentsOfAsync(Guid[] enrolmentIds, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM students.students WHERE "Id" IN (SELECT "StudentId" FROM students.enrolments WHERE "Id" = ANY ({enrolmentIds})) ORDER BY "Id" FOR KEY SHARE
            """, ct);

    /// <summary>For who saves marks on these enrolments: after <see cref="KeepStudentsOfAsync"/>, none of them is replaced or shortened by a transfer (<see cref="LockForReplacingAsync"/>)
    /// before the end of the transaction, and whoever changes one does not wait. Taken before they are read: one that was replaced meanwhile is then not found, and one that was shortened has no such term any more.</summary>
    public async Task KeepEnrolmentsAsync(Guid[] ids, CancellationToken ct)
    {
        await KeepStudentsOfAsync(ids, ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM students.enrolments WHERE \"Id\" = ANY ({ids}) ORDER BY \"Id\" FOR KEY SHARE", ct);
    }

    /// <summary>For a transfer that replaces or shortens these enrolments: whoever saves marks on them (<see cref="KeepEnrolmentsAsync"/>) has saved them, and nobody starts to.
    /// All of them in one call, and in the same order as there. What hangs on the enrolments is read after this. The enrolments themselves are read before it, so that the version
    /// check still refuses one that somebody changed.</summary>
    public Task LockForReplacingAsync(Guid[] ids, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM students.enrolments WHERE \"Id\" = ANY ({ids}) ORDER BY \"Id\" FOR UPDATE", ct);

    /// <summary>What the locks of an enrolment need. Neither ever changes, so they are the only things that are read before the locks. Not
    /// the enrolment itself, because a tracked row stays as it was read first.</summary>
    public Task<LockedBy?> LockedByAsync(Guid enrolmentId, CancellationToken ct) =>
        db.Enrolments.Where(e => e.Id == enrolmentId).Select(e => new LockedBy(e.AcademicYearId, e.StudentId)).FirstOrDefaultAsync(ct);

    internal sealed record LockedBy(Guid YearId, Guid StudentId);

    /// <summary>Whether the student has a running enrolment in an open year besides <paramref name="exceptId"/>. One of a closed year
    /// does not count: it is about to be completed.</summary>
    public async Task<bool> IsEnrolledElsewhereAsync(Guid studentId, Guid exceptId, CancellationToken ct)
    {
        foreach (Guid year in await db.Enrolments.Where(e => e.StudentId == studentId && e.Id != exceptId && e.Status == EnrolmentStatus.Enrolled)
            .Select(e => e.AcademicYearId).Distinct().ToListAsync(ct))
        {
            if (await education.IsYearOpenAsync(year, ct))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks the target of an enrolment in an open year and gives the programme to use (the group's when none is given).</summary>
    public async Task<Result<Guid?>> CheckTargetAsync(Guid branchId, Guid yearId, Guid gradeId, Guid groupId, Guid? programId, CancellationToken ct)
    {
        GroupSummary? group = (await education.GetGroupsAsync([groupId], ct)).SingleOrDefault();
        if (group is null || group.BranchId != branchId || group.AcademicYearId != yearId || group.Status == "Closed")
        {
            return StudentsErrors.GroupInvalid;
        }

        if (group.GradeId is { } groupGrade && groupGrade != gradeId)
        {
            return StudentsErrors.GroupGradeMismatch;
        }

        if ((await education.GetGradesAsync([gradeId], ct)).SingleOrDefault() is not { IsActive: true })
        {
            return StudentsErrors.GradeInvalid;
        }

        Guid? program = programId ?? group.ProgramId;
        if (program is { } p)
        {
            ProgramSummary? found = (await education.GetProgramsAsync([p], ct)).SingleOrDefault();
            if (found is not { IsActive: true } || !found.GradeIds.Contains(gradeId))
            {
                return StudentsErrors.ProgramInvalid;
            }
        }

        return program;
    }

    /// <summary>Whether another enrolment of the student covers a term from <paramref name="fromSequence"/> on.</summary>
    public async Task<bool> OverlapsAsync(Guid studentId, Guid yearId, int fromSequence, IReadOnlyList<TermSummary> terms, Guid? exceptId, CancellationToken ct)
    {
        var seq = terms.ToDictionary(t => t.Id, t => t.Sequence);
        List<Enrolment> rows = await db.Enrolments.AsNoTracking()
            .Where(e => e.StudentId == studentId && e.AcademicYearId == yearId && e.Id != exceptId).ToListAsync(ct);
        return rows.Any(e => (e.EndTermId is { } end ? seq.GetValueOrDefault(end, int.MaxValue) : int.MaxValue) >= fromSequence);
    }

    /// <summary>For each student, the enrolment that says which grade and group they are in: the running one or, between two years, the
    /// one that was completed last. A student who was withdrawn since has none.</summary>
    public async Task<Dictionary<Guid, Enrolment>> CurrentAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        List<Enrolment> rows = await db.Enrolments.AsNoTracking().Where(e => studentIds.Contains(e.StudentId))
            .OrderByDescending(e => e.CreatedAt).ToListAsync(ct);
        return rows.GroupBy(e => e.StudentId)
            .Select(of => of.FirstOrDefault(e => e.Status == EnrolmentStatus.Enrolled) ?? of.First())
            .Where(e => e.Status is EnrolmentStatus.Enrolled or EnrolmentStatus.Completed)
            .ToDictionary(e => e.StudentId);
    }

    public async Task<IReadOnlyList<EnrolmentItem>> ItemsAsync(IReadOnlyList<Enrolment> rows, CancellationToken ct)
    {
        var grades = (await education.GetGradesAsync(rows.Select(r => r.GradeId), ct)).ToDictionary(g => g.Id);
        var groups = (await education.GetGroupsAsync(rows.Select(r => r.GroupId), ct)).ToDictionary(g => g.Id);
        var programs = (await education.GetProgramsAsync(rows.Where(r => r.ProgramId != null).Select(r => r.ProgramId!.Value), ct))
            .ToDictionary(p => p.Id);
        var terms = (await education.GetTermsByIdAsync(rows.Select(r => r.StartTermId)
            .Concat(rows.Where(r => r.EndTermId != null).Select(r => r.EndTermId!.Value)), ct)).ToDictionary(t => t.Id);
        var branchNames = (await branches.GetManyAsync(rows.Select(r => r.BranchId).Distinct(), ct)).ToDictionary(b => b.Id, b => b.NameAr);
        return [.. rows.Select(r =>
        {
            StructureSummary? g = grades.GetValueOrDefault(r.GradeId);
            GroupSummary? gr = groups.GetValueOrDefault(r.GroupId);
            ProgramSummary? p = r.ProgramId is { } pid ? programs.GetValueOrDefault(pid) : null;
            TermSummary? s = terms.GetValueOrDefault(r.StartTermId);
            TermSummary? e = r.EndTermId is { } eid ? terms.GetValueOrDefault(eid) : null;
            return new EnrolmentItem(r.Id, r.StudentId, r.AcademicYearId, r.BranchId, branchNames.GetValueOrDefault(r.BranchId), r.GradeId, g?.NameAr, g?.NameEn,
                r.GroupId, gr?.NameAr, gr?.NameEn, r.ProgramId, p?.NameAr, p?.NameEn, r.StartTermId, s?.NameAr, s?.NameEn, r.EndTermId, e?.NameAr, e?.NameEn,
                r.StudySystem, r.Status.ToString(), r.Version);
        })];
    }

    public async Task<EnrolmentItem> ItemAsync(Enrolment row, CancellationToken ct) => (await ItemsAsync([row], ct)).Single();
}
