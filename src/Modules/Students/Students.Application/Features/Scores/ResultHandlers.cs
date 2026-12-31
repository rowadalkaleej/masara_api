using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Scope;
using Education.Contracts;
using Education.Contracts.Operations;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Enrolments;
using Students.Application.Features.MyChildren;
using Students.Application.Features.Students;
using Students.Contracts;
using Students.Contracts.MyChildren;
using Students.Contracts.Scores;
using Students.Domain;
using Students.Domain.Enrolments;
using Students.Domain.Lists;
using Students.Domain.Scores;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Scores;

/// <summary>
/// A student's results per year (S14): the subjects of the grade, their marks and levels, the calculated totals and
/// the stored year result. For parents only published entries and a published year result are shown (S16).
/// </summary>
internal sealed class ResultReads(StudentsDbContext db, IEducationDirectory education)
{
    public async Task<IReadOnlyList<YearResults>> BuildAsync(Guid studentId, Guid? yearId, bool publishedOnly, CancellationToken ct)
    {
        List<Enrolment> enrolments = await db.Enrolments.AsNoTracking()
            .Where(e => e.StudentId == studentId && (yearId == null || e.AcademicYearId == yearId)).ToListAsync(ct);
        return (await BuildManyAsync(enrolments, publishedOnly, ct)).GetValueOrDefault(studentId) ?? [];
    }

    /// <summary>
    /// The results of many students at once (review fix): the lists, terms, subject periods, marks, levels, scales
    /// and stored year results are read once for all of them, not once per student, enrolment and term. Returns each
    /// student's years, newest first.
    /// </summary>
    public async Task<Dictionary<Guid, List<YearResults>>> BuildManyAsync(IReadOnlyList<Enrolment> enrolments, bool publishedOnly, CancellationToken ct)
    {
        Dictionary<Guid, List<YearResults>> result = [];
        if (enrolments.Count == 0)
        {
            return result;
        }

        List<GeneralGrade> generalGrades = await db.GeneralGrades.AsNoTracking().OrderBy(g => g.Sequence).ToListAsync(ct);
        Dictionary<Guid, MasteryLevel> masteryLevels = await db.MasteryLevels.AsNoTracking().ToDictionaryAsync(l => l.Id, ct);
        List<ResultCalculator.Band> bands = [.. generalGrades.Select(g => new ResultCalculator.Band(g.MinPercent, g.Points, g.Id))];

        Dictionary<Guid, IReadOnlyList<TermSummary>> termsByYear = [];
        foreach (Guid year in enrolments.Select(e => e.AcademicYearId).Distinct())
        {
            termsByYear[year] = await education.GetTermsAsync(year, ct);
        }

        IReadOnlyList<GradeSubjectPeriodSummary> periods = await education.GetGradeSubjectPeriodsAsync(enrolments.Select(e => e.GradeId), ct);
        Guid[] enrolmentIds = [.. enrolments.Select(e => e.Id)];
        Guid[] studentIds = [.. enrolments.Select(e => e.StudentId).Distinct()];
        Guid[] yearIds = [.. termsByYear.Keys];
        ILookup<Guid, SubjectScore> marksByEnrolment = (await db.Scores.AsNoTracking()
            .Where(s => enrolmentIds.Contains(s.EnrolmentId) && (!publishedOnly || s.PublishedAt != null)).ToListAsync(ct)).ToLookup(s => s.EnrolmentId);
        ILookup<Guid, SubjectTermLevel> levelsByEnrolment = (await db.TermLevels.AsNoTracking()
            .Where(s => enrolmentIds.Contains(s.EnrolmentId) && (!publishedOnly || s.PublishedAt != null)).ToListAsync(ct)).ToLookup(s => s.EnrolmentId);
        Dictionary<(Guid, Guid), YearResult> stored = (await db.YearResults.AsNoTracking()
            .Where(r => studentIds.Contains(r.StudentId) && yearIds.Contains(r.AcademicYearId)).ToListAsync(ct))
            .ToDictionary(r => (r.StudentId, r.AcademicYearId));

        // First pass: each student-year's last enrolment and the grade subjects it needs.
        List<(Guid StudentId, Guid YearId, List<Enrolment> Rows, Enrolment Last, HashSet<Guid> SubjectIds)> work = [];
        foreach (IGrouping<(Guid StudentId, Guid YearId), Enrolment> group in enrolments.GroupBy(e => (e.StudentId, e.AcademicYearId)))
        {
            IReadOnlyList<TermSummary> terms = termsByYear[group.Key.YearId];
            var sequence = terms.ToDictionary(t => t.Id, t => t.Sequence);
            List<Enrolment> rows = [.. group];
            Enrolment last = rows.LastOfYear();

            // The grade's subjects in every term an enrolment covers, plus any subject that has marks.
            HashSet<Guid> subjectIds = [.. rows.SelectMany(e => marksByEnrolment[e.Id].Select(m => m.GradeSubjectId)),
                .. rows.SelectMany(e => levelsByEnrolment[e.Id].Select(l => l.GradeSubjectId))];
            foreach (Enrolment e in rows)
            {
                int from = sequence.GetValueOrDefault(e.StartTermId);
                int to = e.EndTermId is { } end ? sequence.GetValueOrDefault(end) : int.MaxValue;
                foreach (TermSummary t in terms.Where(t => t.Sequence >= from && t.Sequence <= to))
                {
                    subjectIds.UnionWith(GradeSubjectPeriodSummary.On(periods, e.GradeId, null, t.StartDate).Select(s => s.GradeSubjectId));
                    if (e.ProgramId is { } program)
                    {
                        subjectIds.UnionWith(GradeSubjectPeriodSummary.On(periods, e.GradeId, program, t.StartDate).Select(s => s.GradeSubjectId));
                    }
                }
            }

            work.Add((group.Key.StudentId, group.Key.YearId, rows, last, subjectIds));
        }

        // Scales once per programme (the effective layout depends on it), for every subject the students need.
        Dictionary<Guid, Dictionary<Guid, GradeSubjectScale>> scales = [];
        foreach (IGrouping<Guid?, (Guid StudentId, Guid YearId, List<Enrolment> Rows, Enrolment Last, HashSet<Guid> SubjectIds)> byProgram in work.GroupBy(w => w.Last.ProgramId))
        {
            scales[byProgram.Key ?? Guid.Empty] = (await education.GetSubjectScalesAsync(byProgram.SelectMany(w => w.SubjectIds).Distinct(), byProgram.Key, ct))
                .ToDictionary(s => s.GradeSubjectId);
        }

        var grades = (await education.GetGradesAsync(work.Select(w => w.Last.GradeId).Distinct(), ct)).ToDictionary(g => g.Id);
        foreach ((Guid StudentId, Guid YearId, List<Enrolment> Rows, Enrolment Last, HashSet<Guid> SubjectIds) w in work.OrderByDescending(w => w.Rows.Max(e => e.CreatedAt)))
        {
            Dictionary<Guid, GradeSubjectScale> available = scales[w.Last.ProgramId ?? Guid.Empty];
            List<GradeSubjectScale> studentScales = [.. available.Values.Where(s => w.SubjectIds.Contains(s.GradeSubjectId))
                .OrderBy(s => s.SubjectSequence).ThenBy(s => s.SubjectCode)];
            YearResults year = Year(w.YearId, w.Last, termsByYear[w.YearId], studentScales,
                [.. w.Rows.SelectMany(e => marksByEnrolment[e.Id])], [.. w.Rows.SelectMany(e => levelsByEnrolment[e.Id])],
                stored.GetValueOrDefault((w.StudentId, w.YearId)) is { } s && (!publishedOnly || s.PublishedAt is not null) ? s : null,
                grades.GetValueOrDefault(w.Last.GradeId), generalGrades, masteryLevels, bands);
            if (!result.TryGetValue(w.StudentId, out List<YearResults>? list))
            {
                result[w.StudentId] = list = [];
            }

            list.Add(year);
        }

        return result;
    }

    private static YearResults Year(
        Guid yearId, Enrolment last, IReadOnlyList<TermSummary> terms, List<GradeSubjectScale> scales,
        List<SubjectScore> marks, List<SubjectTermLevel> levels, YearResult? stored, StructureSummary? grade, List<GeneralGrade> generalGrades,
        Dictionary<Guid, MasteryLevel> masteryLevels, List<ResultCalculator.Band> bands)
    {
        var sequence = terms.ToDictionary(t => t.Id, t => t.Sequence);
        Dictionary<(Guid, Guid), SubjectScore> latest = marks.GroupBy(m => (m.GradeSubjectId, m.ComponentId))
            .ToDictionary(g => g.Key, g => g.MaxBy(x => x.EnteredAt)!);
        ILookup<Guid, SubjectTermLevel> levelsBySubject = levels.ToLookup(l => l.GradeSubjectId);
        List<SubjectResult> subjects = [];
        List<ResultCalculator.Subject> inputs = [];
        foreach (GradeSubjectScale scale in scales)
        {
            List<ComponentMark> componentMarks = [.. scale.Components.Select(c =>
            {
                SubjectScore? m = latest.GetValueOrDefault((scale.GradeSubjectId, c.Id));
                return new ComponentMark(c.Id, c.TermSequence, c.NameAr, c.NameEn, c.MaxMark, m?.Mark, m?.IsAbsent ?? false, m?.IsExempt ?? false,
                    m?.Status.ToString(), m?.PublishedAt is not null);
            })];
            List<PeriodLevel> periodLevels = [.. levelsBySubject[scale.GradeSubjectId]
                .OrderBy(l => sequence.GetValueOrDefault(l.TermId)).ThenBy(l => l.Period)
                .Select(l =>
                {
                    MasteryLevel? level = l.MasteryLevelId is { } id ? masteryLevels.GetValueOrDefault(id) : null;
                    return new PeriodLevel(l.TermId, sequence.GetValueOrDefault(l.TermId), l.Period, l.MasteryLevelId, level?.Code, level?.NameAr, level?.NameEn,
                        l.Status.ToString(), l.PublishedAt is not null);
                })];

            ResultCalculator.Subject input = new(scale.EffectiveLayout, scale.MaxMark, scale.PassMark, scale.CreditHours, scale.Weight,
                [.. componentMarks.Select(m => new ResultCalculator.Component(m.MaxMark, m.Mark, m.IsAbsent, m.IsExempt))]);
            inputs.Add(input);
            ResultCalculator.SubjectOutcome o = ResultCalculator.Calculate(input, bands);
            subjects.Add(new SubjectResult(scale.GradeSubjectId, scale.SubjectCode, scale.SubjectNameAr, scale.SubjectNameEn, scale.EffectiveLayout,
                scale.MaxMark, scale.PassMark, scale.CreditHours, scale.Weight, componentMarks, periodLevels, o.Mark, o.Percent, o.WeightedMark, o.Points, o.Passed));
        }

        ResultCalculator.YearOutcomeSummary summary = ResultCalculator.Summarize(inputs, bands);
        return new YearResults(yearId, last.Id, last.BranchId, last.GradeId, grade?.NameAr, grade?.NameEn,
            [.. terms.OrderBy(t => t.Sequence).Select(t => new TermRef(t.Id, t.Sequence, t.NameAr, t.NameEn))],
            subjects,
            new YearCalculation(summary.TotalWeighted, summary.Average, summary.Gpa, Ref(generalGrades, summary.GeneralGradeId), summary.AllPassed, summary.Complete),
            stored is null ? null : Item(stored, generalGrades));
    }

    public static GeneralGradeRef? Ref(IReadOnlyList<GeneralGrade> grades, Guid? id) =>
        id is { } g && grades.SingleOrDefault(x => x.Id == g) is { } grade ? new GeneralGradeRef(grade.Id, grade.Code, grade.NameAr, grade.NameEn) : null;

    public static YearResultItem Item(YearResult r, IReadOnlyList<GeneralGrade> grades) => new(
        r.Id, r.EnrolmentId, r.ConductMark, r.AttendanceNote, r.TotalWeighted, r.Average, r.Gpa, Ref(grades, r.GeneralGradeId), r.Result?.ToString(),
        r.Session, r.GeneralNote, r.IssuedOn, r.Status.ToString(), r.ApprovedAt, r.PublishedAt, r.Version);

    public async Task<YearResultItem> ItemAsync(YearResult r, CancellationToken ct) =>
        Item(r, await db.GeneralGrades.AsNoTracking().ToListAsync(ct));
}

internal sealed class GetStudentResultsHandler(StudentAccess access, ResultReads reads) : IQueryHandler<GetStudentResultsQuery, IReadOnlyList<YearResults>>
{
    public async Task<Result<IReadOnlyList<YearResults>>> HandleAsync(GetStudentResultsQuery query, CancellationToken ct = default)
    {
        Student? student = await access.FindAsync(query.StudentId, StudentsPermissions.ScoresView, ct)
            ?? await access.FindAsync(query.StudentId, StudentsPermissions.ResultsApprove, ct);
        if (student is null)
        {
            return StudentsErrors.StudentNotFound;
        }

        return Result.Success(await reads.BuildAsync(student.Id, query.AcademicYearId, false, ct));
    }
}

internal sealed class GetGroupResultsHandler(
    StudentsDbContext db, IEducationDirectory education, IScopeContext scope, StudentAccess access, ResultReads reads)
    : IQueryHandler<GetGroupResultsQuery, IReadOnlyList<GroupResultRow>>
{
    public async Task<Result<IReadOnlyList<GroupResultRow>>> HandleAsync(GetGroupResultsQuery query, CancellationToken ct = default)
    {
        if ((await education.GetGroupsAsync([query.GroupId], ct)).SingleOrDefault() is not { } group
            || !await scope.CanAccessBranchAsync(group.BranchId, StudentsPermissions.ScoresView, ct)
                && !await scope.CanAccessBranchAsync(group.BranchId, StudentsPermissions.ResultsApprove, ct))
        {
            return StudentsErrors.SheetNotFound;
        }

        IQueryable<Guid> inGroup = db.Enrolments.Where(e => e.GroupId == group.Id && e.AcademicYearId == group.AcademicYearId).Select(e => e.StudentId);
        List<Student> students = await db.Students.AsNoTracking().Where(s => inGroup.Contains(s.Id)).OrderBy(s => s.FullNameAr).ToListAsync(ct);
        List<Enrolment> enrolments = await db.Enrolments.AsNoTracking()
            .Where(e => inGroup.Contains(e.StudentId) && e.AcademicYearId == group.AcademicYearId).ToListAsync(ct);
        Dictionary<Guid, List<YearResults>> results = await reads.BuildManyAsync(enrolments, false, ct);
        // The results say which enrolment is the last one of the year. Who moved on is in the list of the group where that one is.
        HashSet<Guid> here = [.. enrolments.Where(e => e.GroupId == group.Id).Select(e => e.Id)];
        List<Student> listed = [.. students.Where(s => results.TryGetValue(s.Id, out List<YearResults>? years) && here.Contains(years.Single().EnrolmentId))];
        IReadOnlySet<Guid> viewable = await access.ViewableAsync(listed, ct);
        return Result.Success<IReadOnlyList<GroupResultRow>>([.. listed.Select(s => new GroupResultRow(
            s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn, viewable.Contains(s.Id) ? s.Status.ToString() : null, viewable.Contains(s.Id), results[s.Id].Single()))]);
    }
}

/// <summary>The year result of an enrolment's student and year, for who approves (<c>results.approve</c>) in the branch of the student now, or in the one
/// where that year ended. A branch that the student left during the year reaches nothing, also with the enrolment that they had there.</summary>
internal sealed class YearResultAccess(StudentsDbContext db, StudentAccess access)
{
    public async Task<(Enrolment Enrolment, YearResult? Result)?> FindAsync(Guid enrolmentId, CancellationToken ct)
    {
        if (await db.Enrolments.AsNoTracking().SingleOrDefaultAsync(e => e.Id == enrolmentId, ct) is not { } enrolment
            || await access.FindAsync(enrolment.StudentId, StudentsPermissions.ResultsApprove, ct) is null && !await ApprovesWhereItEndedAsync(enrolment, ct))
        {
            return null;
        }

        return (enrolment, await db.YearResults.SingleOrDefaultAsync(r => r.StudentId == enrolment.StudentId && r.AcademicYearId == enrolment.AcademicYearId, ct));
    }

    /// <summary>The stored result, to approve or publish it. Refused as a conflict when it is not the version that the caller has seen.</summary>
    public async Task<Result<YearResult>> FindSeenAsync(Guid enrolmentId, uint? expectedVersion, CancellationToken ct)
    {
        if (await FindAsync(enrolmentId, ct) is not var (_, stored))
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        if (stored is null)
        {
            return StudentsErrors.YearResultNotFound;
        }

        return expectedVersion == stored.Version ? stored : ConcurrencyErrors.Conflict;
    }

    private async Task<bool> ApprovesWhereItEndedAsync(Enrolment enrolment, CancellationToken ct)
    {
        List<Enrolment> ofYear = await db.Enrolments.AsNoTracking()
            .Where(e => e.StudentId == enrolment.StudentId && e.AcademicYearId == enrolment.AcademicYearId).ToListAsync(ct);
        return await access.CanAsync(ofYear.LastOfYear().BranchId, StudentsPermissions.ResultsApprove, ct);
    }
}

internal sealed class SaveYearResultHandler(StudentsDbContext db, YearResultAccess results, ResultReads reads, EnrolmentReads enrolments)
    : ICommandHandler<SaveYearResultCommand, YearResultItem>
{
    public async Task<Result<YearResultItem>> HandleAsync(SaveYearResultCommand command, CancellationToken ct = default)
    {
        // The result counts the marks on the enrolments of the year, and hangs on the last one. A new enrolment takes marks along and can replace others, so the two run one after the other.
        if (await enrolments.LockedByAsync(command.EnrolmentId, ct) is not { } by)
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        await enrolments.LockEnrolmentsOfAsync(by.StudentId, ct);
        await enrolments.KeepStudentsOfAsync([command.EnrolmentId], ct);
        if (await results.FindAsync(command.EnrolmentId, ct) is not var (enrolment, stored))
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        // Without a version the caller has seen no result, so one that is stored by now is somebody else's.
        if (stored is not null && command.ExpectedVersion != stored.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        List<FieldError> errors = [];
        YearOutcome? outcome = null;
        if (command.Result is { } text)
        {
            if (Enum.TryParse(text, false, out YearOutcome parsed) && Enum.IsDefined(parsed))
            {
                outcome = parsed;
            }
            else
            {
                errors.Add(new("result", "validation.invalid", "Passed, PassedSecondSession or Repeat."));
            }
        }

        if (command.ConductMark is < 0 or > 1000)
        {
            errors.Add(new("conductMark", "validation.out_of_range", "Between 0 and 1000."));
        }

        if (command.Session is < 1 or > 2)
        {
            errors.Add(new("session", "validation.out_of_range", "1 or 2."));
        }

        if (command.AttendanceNote?.Trim().Length > YearResult.NoteMaxLength || command.GeneralNote?.Trim().Length > YearResult.NoteMaxLength)
        {
            errors.Add(new("generalNote", "validation.too_long", "At most 1000 characters."));
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        YearResults year = (await reads.BuildAsync(enrolment.StudentId, enrolment.AcademicYearId, false, ct)).Single();
        if (stored is null)
        {
            stored = YearResult.Create(enrolment.StudentId, enrolment.AcademicYearId);
            db.YearResults.Add(stored);
        }

        stored.Set(year.EnrolmentId, command.ConductMark, command.AttendanceNote,
            outcome ?? (year.Calculated.AllPassed ? YearOutcome.Passed : YearOutcome.Repeat), command.Session, command.GeneralNote, command.IssuedOn);
        stored.SetCalculated(year.Calculated.TotalWeighted, year.Calculated.Average, year.Calculated.Gpa, year.Calculated.GeneralGrade?.Id);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (StudentReads.IsUniqueViolation(ex))
        {
            // Two first saves at the same moment: the other one was first.
            return ConcurrencyErrors.Conflict;
        }

        return await reads.ItemAsync(stored, ct);
    }
}

internal sealed class ApproveYearResultHandler(StudentsDbContext db, YearResultAccess results, ResultReads reads, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ApproveYearResultCommand, YearResultItem>
{
    public async Task<Result<YearResultItem>> HandleAsync(ApproveYearResultCommand command, CancellationToken ct = default)
    {
        Result<YearResult> found = await results.FindSeenAsync(command.EnrolmentId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        YearResult stored = found.Value!;
        stored.Approve(currentUser.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(stored, ct);
    }
}

internal sealed class PublishYearResultHandler(StudentsDbContext db, YearResultAccess results, ResultReads reads, TimeProvider clock)
    : ICommandHandler<PublishYearResultCommand, YearResultItem>
{
    public async Task<Result<YearResultItem>> HandleAsync(PublishYearResultCommand command, CancellationToken ct = default)
    {
        Result<YearResult> found = await results.FindSeenAsync(command.EnrolmentId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        YearResult stored = found.Value!;
        if (stored.Status != ScoreStatus.Approved)
        {
            return StudentsErrors.YearResultNotApproved;
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (stored.Publish(now))
        {
            db.Outbox().Enqueue(new YearResultPublished(Guid.CreateVersion7(), now, stored.StudentId, stored.AcademicYearId));
            await db.SaveChangesAsync(ct);
        }

        return await reads.ItemAsync(stored, ct);
    }
}

/// <summary>A parent's view of a child's results: published entries and a published year result only (S16).</summary>
internal sealed class GetMyChildResultsHandler(ParentAccess parent, ResultReads reads) : IQueryHandler<GetMyChildResultsQuery, IReadOnlyList<YearResults>>
{
    public async Task<Result<IReadOnlyList<YearResults>>> HandleAsync(GetMyChildResultsQuery query, CancellationToken ct = default)
    {
        if (await parent.FindAsync(query.StudentId, ct) is null)
        {
            return StudentsErrors.StudentNotFound;
        }

        return Result.Success(await reads.BuildAsync(query.StudentId, query.AcademicYearId, true, ct));
    }
}
