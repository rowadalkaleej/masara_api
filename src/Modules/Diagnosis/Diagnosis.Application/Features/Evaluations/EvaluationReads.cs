using BuildingBlocks.Outbox;
using Catalog.Contracts;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Evaluations;
using Diagnosis.Contracts.Metrics;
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
internal sealed class EvaluationReads(DiagnosisDbContext db, DiagnosisAccess access, IUserDirectory users)
{
    public async Task<EvaluationScope?> FindAsync(Guid id, CancellationToken ct)
    {
        Evaluation? evaluation = await db.Evaluations.Include(e => e.Sections).Include(e => e.Items).SingleOrDefaultAsync(e => e.Id == id, ct);
        if (evaluation is null || await access.StudentAsync(evaluation.StudentId, ct) is not { } student)
        {
            return null;
        }

        return CanSee(evaluation, student) ? new EvaluationScope(evaluation, student) : null;
    }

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
        List<EvaluationItem> items = [.. e.Items.Where(i => i.IsActive).OrderBy(i => i.HeadingNameEn).ThenBy(i => i.Sequence)];
        return new EvaluationDetails(
            e.Id, e.StudentId, e.BranchId, e.AcademicYearId, e.Type.ToString(), e.Status.ToString(), e.PreviousEvaluationId, e.Reason, e.Summary,
            e.ParentVisibility.ToString(), e.ParentQuestionnaireOpen, e.StartedAt, e.StartedBy, e.SubmittedAt, e.ApprovedAt, e.ApprovedBy,
            [.. e.Sections.OrderBy(s => s.Discipline).Select(s => new EvaluationSectionDto(
                s.Id, s.Discipline.ToString(), s.SubjectId, s.AssigneeId, s.AssigneeId is { } a ? people.GetValueOrDefault(a)?.FullName : null, s.Status.ToString(),
                s.Strengths, s.Weaknesses, s.ReturnReason, s.SubmittedAt, items.Count(i => i.SectionId == s.Id),
                items.Count(i => i.SectionId == s.Id && (i.Staff is not null || i.Respondent == Respondent.Parent)), CanFill(s, scope.Student)))],
            [.. items.Select(i => ToDto(i, previous.GetValueOrDefault(i.SkillId)))],
            scope.Student.Rights.CanManageEvaluations, scope.Student.Rights.CanApprove, e.Version);
    }

    public static EvaluationItemDto ToDto(EvaluationItem i, EvaluationItem? previous) =>
        new(i.Id, i.SectionId, i.SkillId, i.SkillRevision, i.SkillCode, i.NameAr, i.NameEn, i.ObservableBehaviorAr, i.ObservableBehaviorEn, i.HeadingId,
            i.HeadingNameAr, i.HeadingNameEn, i.ScaleId, i.ScaleRevision, i.ScaleCode,
            [.. i.Levels.Select(l => new ScaleLevelItem(l.Value, l.Code, l.NameAr, l.NameEn, l.MeetsMastery))], i.Threshold, i.HigherIsBetter,
            i.Respondent.ToString(), i.Required, i.IsCore, i.SourceDiagnosisIds, ToDto(i.Staff), ToDto(i.Parent), i.Parent?.At, i.IsWeak, i.Decision?.ToString(),
            i.Priority, i.DecisionNote, previous?.Staff?.Level, previous?.Staff?.Number);

    public static AnswerDto? ToDto(Answer? a) => a is null ? null : new AnswerDto(a.State.ToString(), a.Level, a.Number, a.Note);

    public static EvaluationListItem ToListItem(Evaluation e) =>
        new(e.Id, e.StudentId, e.Type.ToString(), e.Status.ToString(), e.StartedAt, e.StartedBy, e.ApprovedAt, e.Items.Count(i => i.IsActive),
            e.Items.Count(i => i.IsActive && i.IsWeak), e.Sections.Count, e.Sections.Count(s => s.Status == SectionStatus.Submitted));
}

/// <summary>Starting an evaluation (R6): the core metrics plus the metrics of every open diagnosis of the student, one
/// item per skill with the Catalog names, scale levels and revisions frozen, in sections per discipline assigned from
/// the care team. Used by the start command and by the IEP module's re-evaluation (E5).</summary>
internal sealed class EvaluationWrites(DiagnosisDbContext db, ICatalogReader catalog, IStudentDirectory students, TimeProvider clock)
{
    public async Task<Result<Evaluation>> StartAsync(Guid studentId, Guid branchId, EvaluationType type, string? reason, Guid? by, CancellationToken ct)
    {
        if (await db.Evaluations.AnyAsync(e => e.StudentId == studentId && (e.Status == EvaluationStatus.InProgress || e.Status == EvaluationStatus.Submitted), ct))
        {
            return DiagnosisErrors.EvaluationOpen;
        }

        Guid? previous = await db.Evaluations.Where(e => e.StudentId == studentId && e.Status == EvaluationStatus.Approved)
            .OrderByDescending(e => e.ApprovedAt).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        if (type != EvaluationType.Initial && previous is null)
        {
            return DiagnosisErrors.EvaluationTypeInvalid;
        }

        List<Guid> diagnoses = await db.StudentDiagnoses
            .Where(s => s.StudentId == studentId && s.Status != DiagnosisStatus.RuledOut && s.Status != DiagnosisStatus.NoLongerApplies)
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
        var evaluation = Evaluation.Start(studentId, branchId, enrolment?.AcademicYearId, type, previous, reason, by, clock.GetUtcNow());
        foreach (ItemSource source in sources)
        {
            evaluation.AddItem(source);
        }

        if (enrolment is not null)
        {
            List<CareTeamMember> team = await db.CareTeam.AsNoTracking()
                .Where(m => m.StudentId == studentId && m.AcademicYearId == enrolment.AcademicYearId).OrderBy(m => m.CreatedAt).ToListAsync(ct);
            foreach (EvaluationSection section in evaluation.Sections)
            {
                CareTeamMember? member = team.FirstOrDefault(m => m.Discipline == section.Discipline && m.SubjectId == section.SubjectId)
                    ?? (section.Discipline == Discipline.SubjectTeacher && section.SubjectId is null
                        ? team.FirstOrDefault(m => m.Discipline == Discipline.SubjectTeacher)
                        : null);
                section.Assign(member?.UserId);
            }
        }

        db.Evaluations.Add(evaluation);
        DateTimeOffset now = clock.GetUtcNow();
        foreach (EvaluationSection section in evaluation.Sections.Where(s => s.AssigneeId is not null))
        {
            db.Outbox().Enqueue(new EvaluationSectionAssigned(Guid.CreateVersion7(), now, evaluation.Id, studentId, section.AssigneeId!.Value, section.Discipline.ToString()));
        }

        if (evaluation.ParentQuestionnaireOpen)
        {
            db.Outbox().Enqueue(new ParentQuestionnaireOpened(Guid.CreateVersion7(), now, evaluation.Id, studentId));
        }

        return evaluation;
    }

    /// <summary>Resolves metrics against the Catalog, one source per skill (the first metric wins its scale and
    /// discipline; the diagnoses are merged). Inactive skills and scales are skipped.</summary>
    public async Task<IReadOnlyList<ItemSource>> SourcesAsync(IReadOnlyList<DiagnosisMetric> metrics, CancellationToken ct)
    {
        var skills = (await catalog.GetSkillsAsync(metrics.Select(m => m.SkillId), ct)).ToDictionary(s => s.Id);
        var scales = (await catalog.GetScalesAsync(metrics.Where(m => m.ScaleId is not null).Select(m => m.ScaleId!.Value), ct))
            .ToDictionary(s => s.Id);
        List<ItemSource> sources = [];
        foreach (IGrouping<Guid, DiagnosisMetric> group in metrics.GroupBy(m => m.SkillId))
        {
            DiagnosisMetric first = group.First();
            if (!skills.TryGetValue(first.SkillId, out CatalogSkill? skill) || !skill.IsActive)
            {
                continue;
            }

            CatalogScale? scale = null;
            if (first.ScaleId is { } scaleId && (!scales.TryGetValue(scaleId, out scale) || !scale.IsActive))
            {
                continue;
            }

            sources.Add(Source(skill, scale, first.Threshold, first.HigherIsBetter, group.Any(m => m.Respondent != first.Respondent) ? Respondent.Both : first.Respondent,
                group.Any(m => m.Required), group.Any(m => m.DiagnosisId is null), [.. group.Where(m => m.DiagnosisId is not null).Select(m => m.DiagnosisId!.Value).Distinct()],
                first.Discipline, first.SubjectId));
        }

        return sources;
    }

    public static ItemSource Source(CatalogSkill skill, CatalogScale? scale, decimal? threshold, bool higherIsBetter, Respondent respondent, bool required, bool isCore,
        IReadOnlyList<Guid> diagnoses, Discipline discipline, Guid? subjectId) =>
        new(skill.Id, skill.Revision, skill.Code, skill.NameAr, skill.NameEn, skill.ObservableBehaviorAr, skill.ObservableBehaviorEn, skill.CategoryId,
            skill.CategoryNameAr, skill.CategoryNameEn, scale?.Id, scale?.Revision, scale?.Code,
            scale is null ? [] : [.. scale.Levels.Select(l => new ScaleLevelSnapshot(l.Value, l.Code, l.NameAr, l.NameEn, l.MeetsMastery))],
            scale is null ? threshold : null, higherIsBetter, respondent, required, isCore, diagnoses, discipline, subjectId);
}
