using BuildingBlocks.Outbox;
using Catalog.Contracts;
using Diagnosis.Contracts;
using Diagnosis.Application.Features.Lookups;
using Diagnosis.Contracts.Evaluations;
using Diagnosis.Contracts.Lookups;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Evaluations;

/// <summary>An evaluation with the caller's view of its student.</summary>
internal sealed record EvaluationScope(Evaluation Evaluation, StudentScope Student);

/// <summary>Loads and maps evaluations (plan A6) and checks who may see or fill them.</summary>
internal sealed class EvaluationReads(DiagnosisDbContext db, DiagnosisAccess access, IUserDirectory users, LookupReads lookups, ICatalogReader catalog)
{
    public async Task<EvaluationScope?> FindAsync(Guid id, CancellationToken ct)
    {
        Evaluation? evaluation = await db.Evaluations.Include(e => e.Sections).Include(e => e.Items).AsSplitQuery().SingleOrDefaultAsync(e => e.Id == id, ct);
        if (evaluation is null || await access.StudentAsync(evaluation.StudentId, ct) is not { } student)
        {
            return null;
        }

        return CanSee(evaluation, student) ? new EvaluationScope(evaluation, student) : null;
    }

    /// <summary>
    /// Locks the evaluation row for the rest of the command's transaction (review 2026-12-11, finding 2), so two saves of
    /// answers to the same evaluation run one after the other: the second sees the first's answer rows and updates them
    /// instead of failing on the one-answer-per-respondent index. Call before loading the evaluation.
    /// </summary>
    public static Task LockAsync(DiagnosisDbContext db, Guid id, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM diagnosis.evaluations WHERE \"Id\" = {id} FOR UPDATE", ct);

    /// <summary>Evaluation viewers, and assignees of one of its sections.</summary>
    public bool CanSee(Evaluation e, StudentScope s) =>
        s.Rights.CanViewEvaluations || s.Rights.CanFill && e.Sections.Any(x => x.AssigneeId == access.UserId);

    public bool CanFill(EvaluationSection section, StudentScope s) =>
        s.Rights.CanManageEvaluations || s.Rights.CanFill && section.AssigneeId is { } a && a == access.UserId;

    public async Task<EvaluationDetails> DetailsAsync(EvaluationScope scope, CancellationToken ct)
    {
        Evaluation e = scope.Evaluation;
        var people = (await users.GetManyAsync(e.Sections.Where(s => s.AssigneeId is not null).Select(s => s.AssigneeId!.Value), ct))
            .ToDictionary(u => u.Id);
        Dictionary<Guid, EvaluationItem> previous = e.PreviousEvaluationId is { } prev
            ? (await db.Items.AsNoTracking().Where(i => i.EvaluationId == prev && i.IsActive).ToListAsync(ct)).GroupBy(i => i.SkillId).ToDictionary(g => g.Key, g => g.First())
            : [];
        Dictionary<Guid, Discipline> disciplines = await lookups.DisciplinesAsync(ct);
        EvaluationType type = (await lookups.TypesAsync(ct))[e.TypeId];
        var domains = (await catalog.GetDomainsAsync(ct)).ToDictionary(d => d.Id);
        List<EvaluationItem> items = [.. e.Items.Where(i => i.IsActive).OrderBy(i => i.Sequence)];
        List<EvaluationSection> sections = [.. e.Sections.OrderBy(s => disciplines[s.DisciplineId].Sequence).ThenBy(s => s.SubjectId)];
        return new EvaluationDetails(
            e.Id, e.StudentId, e.BranchId, e.AcademicYearId, type.Id, type.NameAr, type.NameEn, e.Purpose.ToString(), e.Status.ToString(), e.PreviousEvaluationId,
            e.Reason, e.Summary, e.ParentVisibility.ToString(), e.ParentQuestionnaireOpen, e.StartedAt, e.StartedBy, e.SubmittedAt, e.ApprovedAt, e.ApprovedBy,
            e.WeakBelow, Rating(e),
            [.. sections.Select(s =>
            {
                Discipline d = disciplines[s.DisciplineId];
                return new EvaluationSectionDto(
                    s.Id, d.Id, d.Code, d.NameAr, d.NameEn, d.NeedsSubject, s.SubjectId, s.AssigneeId,
                    s.AssigneeId is { } a ? people.GetValueOrDefault(a)?.FullName : null, s.Status.ToString(), s.Strengths, s.Weaknesses, s.ReturnReason,
                    s.SubmittedAt, items.Count(i => i.SectionId == s.Id), items.Count(i => i.SectionId == s.Id && (i.Staff is not null || i.Respondent == Respondent.Parent)),
                    CanFill(s, scope.Student));
            })],
            [.. items.Select(i => ToDto(i, previous.GetValueOrDefault(i.SkillId)))],
            [.. Summaries(items, i => i.DomainId, id => domains.TryGetValue(id, out CatalogNamed? d) ? (d.NameAr, d.NameEn) : ("", ""))],
            [.. Summaries(items, i => i.HeadingId, id => items.First(i => i.HeadingId == id) is var x ? (x.HeadingNameAr, x.HeadingNameEn) : ("", ""))],
            [.. Summaries(items, i => i.SectionId, id => sections.First(s => s.Id == id) is var x ? (disciplines[x.DisciplineId].NameAr, disciplines[x.DisciplineId].NameEn) : ("", ""))],
            scope.Student.Rights.CanManageEvaluations, scope.Student.Rights.CanApprove, e.Version);
    }

    public static IReadOnlyList<RatingLevelItem> Rating(Evaluation e) => [.. e.Rating.Select(r => new RatingLevelItem(r.Value, r.MeaningAr, r.MeaningEn))];

    /// <summary>Average staff score of the rated items per group, and its percentage of the top number (C3).</summary>
    public static IEnumerable<ScoreSummary> Summaries(IReadOnlyList<EvaluationItem> items, Func<EvaluationItem, Guid?> key, Func<Guid, (string Ar, string En)> name)
    {
        foreach (IGrouping<Guid, EvaluationItem> g in items.Where(i => key(i) is not null).GroupBy(i => key(i)!.Value))
        {
            List<int> scores = [.. g.Where(i => !i.IsQuantity && i.Respondent != Respondent.Parent && i.Staff is { State: ResultState.Scored, Score: not null })
                .Select(i => i.Staff!.Score!.Value)];
            decimal? average = scores.Count == 0 ? null : Math.Round((decimal)scores.Average(), 1);
            (string ar, string en) = name(g.Key);
            yield return new ScoreSummary(g.Key, ar, en, scores.Count, average,
                average is { } avg ? Math.Round(avg * 100 / RatingLevel.Highest, 0) : null, g.Count(i => i.IsWeak));
        }
    }

    public static EvaluationItemDto ToDto(EvaluationItem i, EvaluationItem? previous) =>
        new(i.Id, i.SectionId, i.SkillId, i.SkillRevision, i.SkillCode, i.NameAr, i.NameEn, i.ObservableBehaviorAr, i.ObservableBehaviorEn, i.HeadingId,
            i.HeadingNameAr, i.HeadingNameEn, i.DomainId, i.Unit, i.Threshold, i.HigherIsBetter, i.Respondent.ToString(), i.Required, i.IsCore,
            i.SourceDiagnosisIds, ToDto(i.Staff), ToDto(i.Parent), i.Parent?.At, i.IsWeak, i.Decision?.ToString(), i.Priority, i.DecisionNote,
            previous?.Staff?.Score, previous?.Staff?.Number);

    public static AnswerDto? ToDto(Answer? a) => a is null ? null : new AnswerDto(a.State.ToString(), a.Score, a.Number, a.Note);

    public static EvaluationListItem ToListItem(Evaluation e, EvaluationType type) =>
        new(e.Id, e.StudentId, type.Id, type.NameAr, type.NameEn, e.Purpose.ToString(), e.Status.ToString(), e.StartedAt, e.StartedBy, e.ApprovedAt,
            e.Items.Count(i => i.IsActive), e.Items.Count(i => i.IsActive && i.IsWeak), e.Sections.Count, e.Sections.Count(s => s.Status == SectionStatus.Submitted));
}

/// <summary>Starting an evaluation (R6): the core metrics plus the metrics of every confirmed diagnosis of the student, one
/// item per skill with the Catalog names, scale levels and revisions frozen, in sections per discipline assigned from
/// the care team. Used by the start command and by the IEP module's re-evaluation (E5).</summary>
internal sealed class EvaluationWrites(DiagnosisDbContext db, ICatalogReader catalog, IStudentDirectory students, LookupReads lookups, TimeProvider clock)
{
    public async Task<Result<Evaluation>> StartAsync(Guid studentId, Guid branchId, EvaluationType type, string? reason, Guid? by, CancellationToken ct)
    {
        if (!type.IsActive)
        {
            return DiagnosisErrors.EvaluationTypeInvalid;
        }

        if (await db.Evaluations.AnyAsync(e => e.StudentId == studentId && (e.Status == EvaluationStatus.InProgress || e.Status == EvaluationStatus.Submitted), ct))
        {
            return DiagnosisErrors.EvaluationOpen;
        }

        Guid? previous = await db.Evaluations.Where(e => e.StudentId == studentId && e.Status == EvaluationStatus.Approved)
            .OrderByDescending(e => e.ApprovedAt).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        if (type.Purpose != EvaluationPurpose.Initial && previous is null)
        {
            return DiagnosisErrors.EvaluationTypeInvalid;
        }

        List<Guid> diagnoses = await db.StudentDiagnoses
            // Confirmed diagnoses only (decided 2026-12-11): items of a suspected diagnosis would hint at it to parents.
            .Where(s => s.StudentId == studentId && s.Status == DiagnosisStatus.Confirmed)
            .Select(s => s.DiagnosisId).Distinct().ToListAsync(ct);
        List<DiagnosisMetric> metrics = await db.Metrics.AsNoTracking()
            .Where(m => m.DiagnosisId == null || diagnoses.Contains(m.DiagnosisId.Value))
            .OrderBy(m => m.DiagnosisId == null ? 0 : 1).ThenBy(m => m.Sequence).ToListAsync(ct);
        IReadOnlyList<ItemSource> sources = await SourcesAsync(metrics, ct);
        if (sources.Count == 0)
        {
            return DiagnosisErrors.EvaluationEmpty;
        }

        CurrentEnrolment? enrolment = await students.GetCurrentEnrolmentAsync(studentId, ct);
        List<RatingLevel> rating = await db.RatingLevels.AsNoTracking().OrderBy(l => l.Value).ToListAsync(ct);
        int weakBelow = (await lookups.RatingAsync(ct)).WeakBelow;
        var evaluation = Evaluation.Start(studentId, branchId, enrolment?.AcademicYearId, type, rating, weakBelow, previous, reason, by, clock.GetUtcNow());
        foreach (ItemSource source in sources)
        {
            evaluation.AddItem(source);
        }

        Dictionary<Guid, Discipline> disciplines = await lookups.DisciplinesAsync(ct);
        if (enrolment is not null)
        {
            List<CareTeamMember> team = await db.CareTeam.AsNoTracking()
                .Where(m => m.StudentId == studentId && m.AcademicYearId == enrolment.AcademicYearId).OrderBy(m => m.CreatedAt).ToListAsync(ct);
            foreach (EvaluationSection section in evaluation.Sections)
            {
                CareTeamMember? member = team.FirstOrDefault(m => m.DisciplineId == section.DisciplineId && m.SubjectId == section.SubjectId)
                    ?? (disciplines[section.DisciplineId].NeedsSubject && section.SubjectId is null
                        ? team.FirstOrDefault(m => m.DisciplineId == section.DisciplineId)
                        : null);
                section.Assign(member?.UserId);
            }
        }

        db.Evaluations.Add(evaluation);
        DateTimeOffset now = clock.GetUtcNow();
        foreach (EvaluationSection section in evaluation.Sections.Where(s => s.AssigneeId is not null))
        {
            Discipline d = disciplines[section.DisciplineId];
            db.Outbox().Enqueue(new EvaluationSectionAssigned(Guid.CreateVersion7(), now, evaluation.Id, studentId, section.AssigneeId!.Value, d.NameAr, d.NameEn));
        }

        if (evaluation.ParentQuestionnaireOpen)
        {
            db.Outbox().Enqueue(new ParentQuestionnaireOpened(Guid.CreateVersion7(), now, evaluation.Id, studentId));
        }

        return evaluation;
    }

    /// <summary>Resolves metrics against the Catalog, one source per skill (the first metric with an active discipline
    /// wins its measure and discipline; the diagnoses are merged). Inactive skills are skipped.</summary>
    public async Task<IReadOnlyList<ItemSource>> SourcesAsync(IReadOnlyList<DiagnosisMetric> metrics, CancellationToken ct)
    {
        var skills = (await catalog.GetSkillsAsync(metrics.Select(m => m.SkillId), ct)).ToDictionary(s => s.Id);
        Dictionary<Guid, Discipline> disciplines = await lookups.DisciplinesAsync(ct);
        List<ItemSource> sources = [];
        foreach (IGrouping<Guid, DiagnosisMetric> group in metrics.GroupBy(m => m.SkillId))
        {
            // The first metric whose discipline is active decides the measure and the section.
            if (group.FirstOrDefault(m => disciplines.TryGetValue(m.DisciplineId, out Discipline? d) && d.IsActive) is not { } first
                || !skills.TryGetValue(first.SkillId, out CatalogSkill? skill) || !skill.IsActive)
            {
                continue;
            }

            Discipline discipline = disciplines[first.DisciplineId];

            sources.Add(Source(skill, first.Unit, first.Threshold, first.HigherIsBetter, group.Any(m => m.Respondent != first.Respondent) ? Respondent.Both : first.Respondent,
                group.Any(m => m.Required), group.Any(m => m.DiagnosisId is null), [.. group.Where(m => m.DiagnosisId is not null).Select(m => m.DiagnosisId!.Value).Distinct()],
                discipline, first.SubjectId));
        }

        return sources;
    }

    public static ItemSource Source(CatalogSkill skill, string? unit, decimal? threshold, bool higherIsBetter, Respondent respondent, bool required, bool isCore,
        IReadOnlyList<Guid> diagnoses, Discipline discipline, Guid? subjectId) =>
        new(skill.Id, skill.Revision, skill.Code, skill.NameAr, skill.NameEn, skill.ObservableBehaviorAr, skill.ObservableBehaviorEn, skill.CategoryId,
            skill.CategoryNameAr, skill.CategoryNameEn, skill.DomainId, unit, unit is null ? null : threshold, higherIsBetter, respondent, required, isCore,
            diagnoses, discipline.Id, discipline.NeedsSubject, subjectId);
}
