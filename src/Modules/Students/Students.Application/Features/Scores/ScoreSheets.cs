using BuildingBlocks.Pagination;
using BuildingBlocks;
using BuildingBlocks.Scope;
using Education.Contracts;
using Education.Contracts.Operations;
using Education.Contracts.Teaching;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;
using Students.Contracts.Scores;
using Students.Domain;
using Students.Domain.Enrolments;
using Students.Domain.Scores;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Scores;

/// <summary>A sheet's context: the group, the term, the grade subject's scale, the enrolments it covers and what the
/// caller may do there.</summary>
internal sealed record SheetContext(
    GroupSummary Group,
    TermSummary Term,
    GradeSubjectScale Scale,
    IReadOnlyList<ScaleComponent> Components,
    IReadOnlyList<Enrolment> Enrolments,
    bool CanView,
    bool CanEnter,
    bool CanApprove,
    bool YearOpen)
{
    public bool IsLevels => ScoreSheets.HasLevels(Scale);
}

/// <summary>
/// Reads score sheets (students plan S16): which enrolments a group's sheet covers in a term, the grade subjects that
/// apply to them, and who may view, enter and approve. Teachers with <c>scores.enter_assigned</c> enter only where
/// they hold a teaching assignment for the grade subject (and group, when it names one) in that term.
/// </summary>
internal sealed class ScoreSheets(StudentsDbContext db, IEducationDirectory education, ITeacherDirectory teachers, IScopeContext scope, ICurrentUser currentUser)
{
    public async Task<(GroupSummary Group, TermSummary Term, IReadOnlyList<Enrolment> Enrolments)?> GroupTermAsync(Guid groupId, Guid termId, CancellationToken ct)
    {
        if ((await education.GetGroupsAsync([groupId], ct)).SingleOrDefault() is not { } group)
        {
            return null;
        }

        IReadOnlyList<TermSummary> terms = await education.GetTermsAsync(group.AcademicYearId, ct);
        if (terms.SingleOrDefault(t => t.Id == termId) is not { } term)
        {
            return null;
        }

        var sequence = terms.ToDictionary(t => t.Id, t => t.Sequence);
        List<Enrolment> rows = await db.Enrolments.AsNoTracking().Where(e => e.GroupId == groupId && e.AcademicYearId == group.AcademicYearId).ToListAsync(ct);
        return (group, term, [.. rows.Where(e => Covers(e.StartTermId, e.EndTermId, term, sequence))]);
    }

    /// <summary>Whether an enrolment with this first and last term is on the sheets of the term.</summary>
    private static bool Covers(Guid startTermId, Guid? endTermId, TermSummary term, IReadOnlyDictionary<Guid, int> sequence) =>
        sequence.GetValueOrDefault(startTermId) <= term.Sequence && (endTermId is not { } end || sequence.GetValueOrDefault(end) >= term.Sequence);

    /// <summary>Whether a student of the programme is on the sheets of a grade subject: a default is for everybody, a variant for its programme.</summary>
    private static bool IsFor(Guid? subjectProgramId, Guid? programId) => subjectProgramId is null || subjectProgramId == programId;

    /// <summary>Whether the sheets with this scale show and approve mastery levels, and no marks.</summary>
    internal static bool HasLevels(GradeSubjectScale scale) => scale.EffectiveLayout == ResultCalculator.MasteryLevels;

    /// <summary>For each of the branches, how many sheets (group × subject × term) have entries that are submitted and wait for approval. By the rule of <see cref="LoadAsync"/>
    /// and of the approval: an entry that no sheet approves any more waits nowhere, for example one of a subject that the grade of the student does not have, or a mark where the
    /// sheet has levels. The component of a mark does not matter, because the approval does not ask for it. The number of queries does not depend on how many entries or sheets
    /// there are: the layouts are read once for each programme of the groups, and everything else once.</summary>
    public async Task<Dictionary<Guid, int>> WaitingAsync(IReadOnlyCollection<Guid> branchIds, CancellationToken ct)
    {
        if (branchIds.Count == 0)
        {
            return [];
        }

        var submitted = db.Scores.AsNoTracking().Where(s => s.Status == ScoreStatus.Submitted)
            .Select(s => new { s.EnrolmentId, s.GradeSubjectId, s.TermId, IsLevel = false })
            .Concat(db.TermLevels.AsNoTracking().Where(l => l.Status == ScoreStatus.Submitted)
                .Select(l => new { l.EnrolmentId, l.GradeSubjectId, l.TermId, IsLevel = true }));
        var entries = await (
                from s in submitted
                join e in db.Enrolments.AsNoTracking() on s.EnrolmentId equals e.Id
                where branchIds.Contains(e.BranchId)
                select new { e.BranchId, e.GroupId, e.ProgramId, e.StartTermId, e.EndTermId, s.GradeSubjectId, s.TermId, s.IsLevel })
            .Distinct().ToListAsync(ct);
        if (entries.Count == 0)
        {
            return [];
        }

        var groups = (await education.GetGroupsAsync(entries.Select(e => e.GroupId).Distinct(), ct)).ToDictionary(g => g.Id);
        var terms = (await education.GetTermsByIdAsync(
            entries.SelectMany(e => new[] { e.TermId, e.StartTermId, e.EndTermId ?? e.TermId }).Distinct(), ct)).ToDictionary(t => t.Id);
        var sequence = terms.ToDictionary(t => t.Key, t => t.Value.Sequence);
        ILookup<Guid, GradeSubjectPeriodSummary> periods = (await education.GetGradeSubjectPeriodsAsync(
            groups.Values.Select(g => g.GradeId).OfType<Guid>().Distinct(), ct)).ToLookup(p => p.GradeSubjectId);
        HashSet<(Guid? ProgramId, Guid GradeSubjectId)> withLevels = [];
        foreach (var ofProgram in entries.Where(e => groups.ContainsKey(e.GroupId)).GroupBy(e => groups[e.GroupId].ProgramId))
        {
            withLevels.UnionWith((await education.GetSubjectScalesAsync(ofProgram.Select(e => e.GradeSubjectId).Distinct(), ofProgram.Key, ct))
                .Where(HasLevels).Select(s => (ofProgram.Key, s.GradeSubjectId)));
        }

        return entries
            .Where(e => groups.TryGetValue(e.GroupId, out GroupSummary? group) && terms.TryGetValue(e.TermId, out TermSummary? term)
                && Covers(e.StartTermId, e.EndTermId, term, sequence)
                && periods[e.GradeSubjectId].Any(p => p.GradeId == group.GradeId && IsFor(p.ProgramId, e.ProgramId) && p.AppliesOn(term.StartDate))
                && e.IsLevel == withLevels.Contains((group.ProgramId, e.GradeSubjectId)))
            .Select(e => (e.BranchId, e.GroupId, e.GradeSubjectId, e.TermId)).Distinct()
            .CountBy(e => e.BranchId).ToDictionary();
    }

    /// <summary>For saving the sheet: the year of the group stays as it is to the end of the command
    /// (<see cref="IEducationDirectory.KeepYearAsync"/>). Only that year, which never changes, is read before the lock; the
    /// sheet is loaded after this. A group that does not exist has no sheet either.</summary>
    public async Task KeepYearAsync(Guid groupId, CancellationToken ct)
    {
        if ((await education.GetGroupsAsync([groupId], ct)).SingleOrDefault() is { } group)
        {
            await education.KeepYearAsync(group.AcademicYearId, ct);
        }
    }

    /// <summary>The grade subjects that apply to the group's grade in the term: the defaults and the variants of the
    /// programmes its students follow.</summary>
    public async Task<IReadOnlyList<GradeSubjectScale>> SubjectsAsync(GroupSummary group, TermSummary term, IReadOnlyList<Enrolment> rows, CancellationToken ct)
    {
        if (group.GradeId is not { } grade)
        {
            return [];
        }

        // One read of the grade's subject periods (review fix), then the defaults and each programme's variants.
        IReadOnlyList<GradeSubjectPeriodSummary> periods = await education.GetGradeSubjectPeriodsAsync([grade], ct);
        HashSet<Guid?> programs = [null, .. rows.Select(r => r.ProgramId).Append(group.ProgramId).OfType<Guid>().Select(p => (Guid?)p)];
        HashSet<Guid> ids = [.. periods.Where(p => programs.Contains(p.ProgramId) && p.AppliesOn(term.StartDate)).Select(p => p.GradeSubjectId)];

        return await education.GetSubjectScalesAsync(ids, group.ProgramId, ct);
    }

    public async Task<bool> CanEnterAsync(Guid branchId, Guid gradeSubjectId, Guid groupId, Guid termId, CancellationToken ct) =>
        await scope.CanAccessBranchAsync(branchId, StudentsPermissions.ScoresEnter, ct)
        || await scope.CanAccessBranchAsync(branchId, StudentsPermissions.ScoresEnterAssigned, ct)
            && currentUser.UserId is { } me
            && (await teachers.GetTeachersOfAsync(branchId, gradeSubjectId, groupId, termId, ct)).Any(a => a.UserId == me);

    /// <summary>The grade subjects the caller may enter in the group and term: null means all (<c>scores.enter</c>);
    /// otherwise those of the caller's own assignments (<c>scores.enter_assigned</c>), read once for every subject
    /// (review fix: one query per subject before).</summary>
    public async Task<HashSet<Guid>?> EnterableAsync(Guid branchId, Guid groupId, Guid termId, CancellationToken ct)
    {
        if (await scope.CanAccessBranchAsync(branchId, StudentsPermissions.ScoresEnter, ct))
        {
            return null;
        }

        if (!await scope.CanAccessBranchAsync(branchId, StudentsPermissions.ScoresEnterAssigned, ct) || currentUser.UserId is not { } me)
        {
            return [];
        }

        return [.. (await teachers.GetAssignmentsAsync(me, termId, ct))
            .Where(a => a.BranchId == branchId && a.GradeSubjectId is not null && (a.GroupId == null || a.GroupId == groupId))
            .Select(a => a.GradeSubjectId!.Value)];
    }

    public Task<bool> CanApproveAsync(Guid branchId, CancellationToken ct) =>
        scope.CanAccessBranchAsync(branchId, StudentsPermissions.ResultsApprove, ct);

    public async Task<Result<SheetContext>> LoadAsync(Guid groupId, Guid termId, Guid gradeSubjectId, CancellationToken ct)
    {
        if (await GroupTermAsync(groupId, termId, ct) is not var (group, term, enrolments))
        {
            return StudentsErrors.SheetNotFound;
        }

        if ((await SubjectsAsync(group, term, enrolments, ct)).SingleOrDefault(s => s.GradeSubjectId == gradeSubjectId) is not { } scale)
        {
            return StudentsErrors.SheetNotFound;
        }

        bool canEnter = await CanEnterAsync(group.BranchId, gradeSubjectId, groupId, termId, ct);
        bool canApprove = await CanApproveAsync(group.BranchId, ct);
        bool canView = canEnter || canApprove || await scope.CanAccessBranchAsync(group.BranchId, StudentsPermissions.ScoresView, ct);
        if (!canView)
        {
            return StudentsErrors.SheetNotFound;
        }

        List<Enrolment> rows = [.. enrolments.Where(e => IsFor(scale.ProgramId, e.ProgramId))];
        return new SheetContext(group, term, scale, [.. scale.Components.Where(c => c.TermSequence == term.Sequence)], rows,
            canView, canEnter, canApprove, await education.IsYearOpenAsync(group.AcademicYearId, ct));
    }

    public static SheetComponent Component(ScaleComponent c) => new(c.Id, c.TermSequence, c.NameAr, c.NameEn, c.MaxMark);

    public static SubjectScaleInfo Info(GradeSubjectScale s) => new(
        s.GradeSubjectId, s.SubjectId, s.ProgramId, s.SubjectCode, s.SubjectNameAr, s.SubjectNameEn, s.MaxMark, s.PassMark, s.CreditHours, s.Weight,
        s.EffectiveLayout, [.. s.Components.Select(Component)]);

    public async Task<ScoreSheet> SheetAsync(SheetContext c, int? period, CancellationToken ct)
    {
        Guid[] enrolmentIds = [.. c.Enrolments.Select(e => e.Id)];
        Guid[] studentIds = [.. c.Enrolments.Select(e => e.StudentId)];
        var students = await db.Students.AsNoTracking().Where(s => studentIds.Contains(s.Id))
            .Select(s => new { s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn }).ToDictionaryAsync(s => s.Id, ct);
        List<SubjectScore> marks = c.IsLevels ? [] : await db.Scores.AsNoTracking()
            .Where(s => enrolmentIds.Contains(s.EnrolmentId) && s.GradeSubjectId == c.Scale.GradeSubjectId && s.TermId == c.Term.Id).ToListAsync(ct);
        List<SubjectTermLevel> levels = !c.IsLevels ? [] : await db.TermLevels.AsNoTracking()
            .Where(s => enrolmentIds.Contains(s.EnrolmentId) && s.GradeSubjectId == c.Scale.GradeSubjectId && s.TermId == c.Term.Id && s.Period == period)
            .ToListAsync(ct);

        List<ScoreSheetRow> rows = [.. c.Enrolments.Where(e => students.ContainsKey(e.StudentId)).Select(e =>
        {
            var student = students[e.StudentId];
            List<ScoreCell> cells = [.. c.Components.Select(component =>
                marks.SingleOrDefault(m => m.EnrolmentId == e.Id && m.ComponentId == component.Id) is { } m
                    ? new ScoreCell(component.Id, m.Mark, m.IsAbsent, m.IsExempt, m.Status.ToString(), m.PublishedAt)
                    : new ScoreCell(component.Id, null, false, false, null, null))];
            LevelCell? level = !c.IsLevels ? null
                : levels.SingleOrDefault(l => l.EnrolmentId == e.Id) is { } l ? new LevelCell(l.MasteryLevelId, l.Status.ToString(), l.PublishedAt)
                : new LevelCell(null, null, null);
            return new ScoreSheetRow(e.Id, e.StudentId, student.StudentNumber, student.FullNameAr, student.FullNameEn, cells, level);
        }).OrderBy(r => r.FullNameAr, PersonSort.Names)];

        return new ScoreSheet(c.Group.Id, c.Term.Id, c.Term.Sequence, c.IsLevels ? period : null, Info(c.Scale), [.. c.Components.Select(Component)],
            c.CanEnter && c.YearOpen, c.CanApprove, c.YearOpen, rows);
    }
}
