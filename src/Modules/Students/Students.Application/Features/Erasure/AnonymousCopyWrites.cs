using BuildingBlocks.Erasure;
using Education.Contracts;
using Education.Contracts.Operations;
using Microsoft.EntityFrameworkCore;
using Students.Application.Features.Enrolments;
using Students.Contracts.Erasure;
using Students.Domain.Enrolments;
using Students.Domain.Erasure;
using Students.Domain.Scores;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>Copies what stays for analysis, made as broad as it takes for the rows not to point to one child.</summary>
internal sealed class AnonymousCopyWrites(StudentsDbContext db, IEducationDirectory education, IStudentDiagnoses diagnoses)
{
    /// <summary>A student who was never enrolled has no results, and leaves nothing.</summary>
    public async Task AddAsync(StudentErasure erasure, CancellationToken ct)
    {
        Guid id = erasure.StudentId;
        List<Enrolment> enrolments = await db.Enrolments.AsNoTracking().Where(e => e.StudentId == id).ToListAsync(ct);
        if (enrolments.Count == 0)
        {
            return;
        }

        erasure.LeavesResults = true;
        IReadOnlyList<StudentTraits> exact = await TraitsAsync(enrolments, ct);
        List<StudentTraits> others = await OthersAsync(id, [.. exact.Select(y => y.AcademicYearId).Distinct()], ct);
        var left = Rarity.Resolve(exact, others).Zip(enrolments).ToDictionary(p => p.Second.Id, p => p.First);
        StudentTraits any = left.Values.First();
        erasure.HidesDiagnosis = any.Broadness >= Broadness.CategoryOnly;
        db.AnonymousStudents.Add(new AnonymousStudent
        {
            Id = erasure.AnonymousId,
            Gender = await db.Students.Where(s => s.Id == id).Select(s => s.Gender).SingleAsync(ct),
            City = any.City,
            DiagnosisIds = [.. any.DiagnosisIds.Order()],
            CategoryIds = [.. any.CategoryIds.Order()],
            Broadness = any.Broadness,
        });
        db.AnonymousEnrolments.AddRange(enrolments.Select(e => new AnonymousEnrolment
        {
            AnonymousStudentId = erasure.AnonymousId,
            AcademicYearId = e.AcademicYearId,
            BranchId = e.BranchId,
            AgeFrom = left[e.Id].AgeFrom,
            AgeTo = left[e.Id].AgeTo,
            GradeId = left[e.Id].GradeId,
            StageId = left[e.Id].StageId,
            ProgramId = left[e.Id].GradeId is null ? null : e.ProgramId,
            Status = e.Status,
        }));
        await AddResultsAsync(erasure, enrolments.ToDictionary(e => e.Id, e => e.AcademicYearId), ct);
    }

    /// <summary>One for each enrolment, in their order.</summary>
    private async Task<IReadOnlyList<StudentTraits>> TraitsAsync(IReadOnlyList<Enrolment> enrolments, CancellationToken ct)
    {
        Guid[] ids = [.. enrolments.Select(e => e.StudentId).Distinct()];
        var students = await db.Students.Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.DateOfBirth, s.Address.City }).ToDictionaryAsync(s => s.Id, ct);
        IReadOnlyDictionary<Guid, StudentDiagnoses> had = await diagnoses.GetAsync(ids, ct);
        var starts = (await education.GetYearsAsync(enrolments.Select(e => e.AcademicYearId).Distinct(), ct)).ToDictionary(y => y.Id, y => y.StartDate);
        IReadOnlyDictionary<Guid, Guid> stages = await education.GetStagesOfGradesAsync(enrolments.Select(e => e.GradeId), ct);
        StudentDiagnoses none = new(new HashSet<Guid>(), new HashSet<Guid>());
        return [.. enrolments.Select(e =>
        {
            int age = Rarity.AgeOn(students[e.StudentId].DateOfBirth, starts[e.AcademicYearId]);
            StudentDiagnoses of = had.GetValueOrDefault(e.StudentId, none);
            return new StudentTraits(e.AcademicYearId, students[e.StudentId].City, age, age, e.GradeId, stages[e.GradeId], of.DiagnosisIds, of.CategoryIds);
        })];
    }

    /// <summary>The other students of these years, each once in a year: with the last enrolment of the year.</summary>
    private async Task<List<StudentTraits>> OthersAsync(Guid studentId, Guid[] years, CancellationToken ct)
    {
        List<Enrolment> enrolments = await db.Enrolments.AsNoTracking().Where(e => years.Contains(e.AcademicYearId) && e.StudentId != studentId).ToListAsync(ct);
        List<StudentTraits> others = [.. await TraitsAsync(
            [.. enrolments.GroupBy(e => (e.StudentId, e.AcademicYearId)).Select(g => g.LastOfYear())], ct)];

        var erased = await db.AnonymousEnrolments.Where(e => years.Contains(e.AcademicYearId))
            .Join(db.AnonymousStudents, e => e.AnonymousStudentId, s => s.Id, (e, s) => new { Enrolment = e, Student = s }).AsNoTracking().ToListAsync(ct);
        others.AddRange(erased.GroupBy(x => (x.Student.Id, x.Enrolment.AcademicYearId)).Select(g => g.First()).Select(x => new StudentTraits(
            x.Enrolment.AcademicYearId, x.Student.City, x.Enrolment.AgeFrom, x.Enrolment.AgeTo, x.Enrolment.GradeId, x.Enrolment.StageId,
            x.Student.DiagnosisIds.ToHashSet(), x.Student.CategoryIds.ToHashSet(), x.Student.Broadness)));
        return others;
    }

    private async Task AddResultsAsync(StudentErasure erasure, Dictionary<Guid, Guid> years, CancellationToken ct)
    {
        List<SubjectScore> scores = await db.Scores.AsNoTracking().Where(s => s.StudentId == erasure.StudentId).ToListAsync(ct);
        List<SubjectTermLevel> levels = await db.TermLevels.AsNoTracking().Where(l => l.StudentId == erasure.StudentId).ToListAsync(ct);
        var scales = (await education.GetSubjectScalesAsync(scores.Select(s => s.GradeSubjectId).Concat(levels.Select(l => l.GradeSubjectId)).Distinct(), null, ct))
            .ToDictionary(s => s.GradeSubjectId);
        var terms = (await education.GetTermsByIdAsync(scores.Select(s => s.TermId).Concat(levels.Select(l => l.TermId)).Distinct(), ct)).ToDictionary(t => t.Id, t => t.Sequence);
        db.AnonymousMarks.AddRange(scores.Select(s => new AnonymousMark
        {
            AnonymousStudentId = erasure.AnonymousId,
            AcademicYearId = years[s.EnrolmentId],
            SubjectId = scales[s.GradeSubjectId].SubjectId,
            TermSequence = terms[s.TermId],
            MaxMark = scales[s.GradeSubjectId].Components.FirstOrDefault(c => c.Id == s.ComponentId)?.MaxMark,
            Mark = s.Mark,
            IsAbsent = s.IsAbsent,
            IsExempt = s.IsExempt,
            Status = s.Status,
        }));
        db.AnonymousMarks.AddRange(levels.Select(l => new AnonymousMark
        {
            AnonymousStudentId = erasure.AnonymousId,
            AcademicYearId = years[l.EnrolmentId],
            SubjectId = scales[l.GradeSubjectId].SubjectId,
            TermSequence = terms[l.TermId],
            Period = l.Period,
            MasteryLevelId = l.MasteryLevelId,
            Status = l.Status,
        }));
        db.AnonymousYearResults.AddRange((await db.YearResults.AsNoTracking().Where(r => r.StudentId == erasure.StudentId).ToListAsync(ct)).Select(r => new AnonymousYearResult
        {
            AnonymousStudentId = erasure.AnonymousId,
            AcademicYearId = r.AcademicYearId,
            ConductMark = r.ConductMark,
            TotalWeighted = r.TotalWeighted,
            Average = r.Average,
            Gpa = r.Gpa,
            GeneralGradeId = r.GeneralGradeId,
            Result = r.Result,
            Session = r.Session,
            Status = r.Status,
        }));
    }
}
