using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Education.Contracts;
using Education.Contracts.Operations;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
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
        List<GeneralGrade> generalGrades = await db.GeneralGrades.AsNoTracking().OrderBy(g => g.Sequence).ToListAsync(ct);
        Dictionary<Guid, MasteryLevel> masteryLevels = await db.MasteryLevels.AsNoTracking().ToDictionaryAsync(l => l.Id, ct);
        List<ResultCalculator.Band> bands = [.. generalGrades.Select(g => new ResultCalculator.Band(g.MinPercent, g.Points, g.Id))];

        List<YearResults> years = [];
        foreach (IGrouping<Guid, Enrolment> year in enrolments.GroupBy(e => e.AcademicYearId).OrderByDescending(y => y.Max(e => e.CreatedAt)))
        {
            years.Add(await YearAsync(studentId, year.Key, [.. year], publishedOnly, generalGrades, masteryLevels, bands, ct));
        }

        return years;
    }

    private async Task<YearResults> YearAsync(
        Guid studentId, Guid yearId, List<Enrolment> rows, bool publishedOnly, List<GeneralGrade> generalGrades,
        Dictionary<Guid, MasteryLevel> masteryLevels, List<ResultCalculator.Band> bands, CancellationToken ct)
    {
        IReadOnlyList<TermSummary> terms = await education.GetTermsAsync(yearId, ct);
        var sequence = terms.ToDictionary(t => t.Id, t => t.Sequence);
        Enrolment last = rows.OrderByDescending(e => sequence.GetValueOrDefault(e.StartTermId)).ThenByDescending(e => e.CreatedAt).First();
        Guid[] enrolmentIds = [.. rows.Select(e => e.Id)];

        List<SubjectScore> marks = await db.Scores.AsNoTracking()
            .Where(s => enrolmentIds.Contains(s.EnrolmentId) && (!publishedOnly || s.PublishedAt != null)).ToListAsync(ct);
        List<SubjectTermLevel> levels = await db.TermLevels.AsNoTracking()
            .Where(s => enrolmentIds.Contains(s.EnrolmentId) && (!publishedOnly || s.PublishedAt != null)).ToListAsync(ct);

        // The grade's subjects in every term an enrolment covers, plus any subject that has marks.
        HashSet<Guid> subjectIds = [.. marks.Select(m => m.GradeSubjectId), .. levels.Select(l => l.GradeSubjectId)];
        foreach (Enrolment e in rows)
        {
            int from = sequence.GetValueOrDefault(e.StartTermId);
            int to = e.EndTermId is { } end ? sequence.GetValueOrDefault(end) : int.MaxValue;
            foreach (TermSummary t in terms.Where(t => t.Sequence >= from && t.Sequence <= to))
            {
                subjectIds.UnionWith((await education.GetGradeSubjectsAsync(e.GradeId, null, t.StartDate, ct)).Select(s => s.GradeSubjectId));
                if (e.ProgramId is { } program)
                {
                    subjectIds.UnionWith((await education.GetGradeSubjectsAsync(e.GradeId, program, t.StartDate, ct)).Select(s => s.GradeSubjectId));
                }
            }
        }

        IReadOnlyList<GradeSubjectScale> scales = await education.GetSubjectScalesAsync(subjectIds, last.ProgramId, ct);
        List<SubjectResult> subjects = [];
        List<ResultCalculator.Subject> inputs = [];
        foreach (GradeSubjectScale scale in scales)
        {
            List<ComponentMark> componentMarks = [.. scale.Components.Select(c =>
            {
                SubjectScore? m = marks.Where(x => x.GradeSubjectId == scale.GradeSubjectId && x.ComponentId == c.Id).MaxBy(x => x.EnteredAt);
                return new ComponentMark(c.Id, c.TermSequence, c.NameAr, c.NameEn, c.MaxMark, m?.Mark, m?.IsAbsent ?? false, m?.IsExempt ?? false,
                    m?.Status.ToString(), m?.PublishedAt is not null);
            })];
            List<PeriodLevel> periodLevels = [.. levels.Where(l => l.GradeSubjectId == scale.GradeSubjectId)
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
        YearResult? stored = await db.YearResults.AsNoTracking().SingleOrDefaultAsync(r => r.StudentId == studentId && r.AcademicYearId == yearId, ct);
        if (publishedOnly && stored?.PublishedAt is null)
        {
            stored = null;
        }

        StructureSummary? grade = (await education.GetGradesAsync([last.GradeId], ct)).SingleOrDefault();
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

/// <summary>The year result of an enrolment's student and year, for the approver (<c>results.approve</c>).</summary>
internal sealed class YearResultAccess(StudentsDbContext db, StudentAccess access)
{
    public async Task<(Enrolment Enrolment, YearResult? Result)?> FindAsync(Guid enrolmentId, CancellationToken ct)
    {
        if (await db.Enrolments.AsNoTracking().SingleOrDefaultAsync(e => e.Id == enrolmentId, ct) is not { } enrolment
            || await access.FindAsync(enrolment.StudentId, StudentsPermissions.ResultsApprove, ct) is null)
        {
            return null;
        }

        return (enrolment, await db.YearResults.SingleOrDefaultAsync(r => r.StudentId == enrolment.StudentId && r.AcademicYearId == enrolment.AcademicYearId, ct));
    }
}

internal sealed class SaveYearResultHandler(StudentsDbContext db, YearResultAccess results, ResultReads reads)
    : ICommandHandler<SaveYearResultCommand, YearResultItem>
{
    public async Task<Result<YearResultItem>> HandleAsync(SaveYearResultCommand command, CancellationToken ct = default)
    {
        if (await results.FindAsync(command.EnrolmentId, ct) is not var (enrolment, stored))
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        if (command.ExpectedVersion is { } v && stored is not null && v != stored.Version)
        {
            return BuildingBlocks.Concurrency.ConcurrencyErrors.Conflict;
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
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(stored, ct);
    }
}

internal sealed class ApproveYearResultHandler(StudentsDbContext db, YearResultAccess results, ResultReads reads, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ApproveYearResultCommand, YearResultItem>
{
    public async Task<Result<YearResultItem>> HandleAsync(ApproveYearResultCommand command, CancellationToken ct = default)
    {
        if (await results.FindAsync(command.EnrolmentId, ct) is not var (_, stored))
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        if (stored is null)
        {
            return StudentsErrors.YearResultNotFound;
        }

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
        if (await results.FindAsync(command.EnrolmentId, ct) is not var (_, stored))
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        if (stored is null)
        {
            return StudentsErrors.YearResultNotFound;
        }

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
