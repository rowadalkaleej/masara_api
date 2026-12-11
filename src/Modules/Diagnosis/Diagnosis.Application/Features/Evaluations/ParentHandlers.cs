using BuildingBlocks;
using BuildingBlocks.Messaging;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Evaluations;
using Diagnosis.Contracts.Lookups;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Domain.Evaluations;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Evaluations;

/// <summary>The parent area (plan A7): a guardian with access of the child sees the confirmed diagnoses' names,
/// answers the parent items of a running evaluation (E1), and sees approved evaluations as far as the supervisor
/// allowed (E6). Another child answers 404.</summary>
internal sealed class ParentAccess(IStudentDirectory students, ICurrentUser currentUser)
{
    public async Task<bool> IsGuardianAsync(Guid studentId, CancellationToken ct) =>
        currentUser.UserId is { } me && await students.IsGuardianWithAccessAsync(me, studentId, ct);

    public Guid? UserId => currentUser.UserId;
}

internal sealed class ChildDiagnosesHandler(DiagnosisDbContext db, ParentAccess parents) : IQueryHandler<ChildDiagnosesQuery, IReadOnlyList<ChildDiagnosisItem>>
{
    public async Task<Result<IReadOnlyList<ChildDiagnosisItem>>> HandleAsync(ChildDiagnosesQuery query, CancellationToken ct = default)
    {
        if (!await parents.IsGuardianAsync(query.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        List<StudentDiagnosis> records = await db.StudentDiagnoses.AsNoTracking()
            .Where(s => s.StudentId == query.StudentId && s.Status == DiagnosisStatus.Confirmed).ToListAsync(ct);
        Guid[] ids = [.. records.Select(r => r.DiagnosisId)];
        Dictionary<Guid, DiagnosisDefinition> definitions = await db.Diagnoses.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        return records.OrderByDescending(r => r.IsPrimary)
            .Select(r => new ChildDiagnosisItem(r.DiagnosisId, definitions[r.DiagnosisId].NameAr, definitions[r.DiagnosisId].NameEn, r.IsPrimary)).ToList();
    }
}

internal sealed class ChildQuestionnairesHandler(DiagnosisDbContext db, ParentAccess parents) : IQueryHandler<ChildQuestionnairesQuery, IReadOnlyList<Questionnaire>>
{
    public async Task<Result<IReadOnlyList<Questionnaire>>> HandleAsync(ChildQuestionnairesQuery query, CancellationToken ct = default)
    {
        if (!await parents.IsGuardianAsync(query.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        List<Evaluation> list = await db.Evaluations.AsNoTracking().Include(e => e.Items)
            .Where(e => e.StudentId == query.StudentId && e.Status != EvaluationStatus.Cancelled
                && e.Items.Any(i => i.IsActive && i.Respondent != Respondent.Staff))
            .OrderByDescending(e => e.StartedAt).Take(10).AsSplitQuery().ToListAsync(ct);
        Dictionary<Guid, EvaluationType> types = await db.EvaluationTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
        return list.Select(e => Map(e, types[e.TypeId])).ToList();
    }

    internal static Questionnaire Map(Evaluation e, EvaluationType type) =>
        new(e.Id, e.StudentId, type.NameAr, type.NameEn, e.ParentQuestionnaireOpen, e.StartedAt, EvaluationReads.Rating(e),
            [.. e.Items.Where(i => i.IsActive && i.Respondent != Respondent.Staff).OrderBy(i => i.Sequence).Select(i => new QuestionnaireItem(
                i.Id, i.NameAr, i.NameEn, i.ObservableBehaviorAr, i.ObservableBehaviorEn, i.HeadingNameAr, i.HeadingNameEn, i.Unit,
                EvaluationReads.ToDto(i.Parent)))]);
}

/// <summary>E1: parents answer their items until the evaluation is submitted; their answers never make weak points.</summary>
internal sealed class SaveQuestionnaireHandler(DiagnosisDbContext db, ParentAccess parents, TimeProvider clock) : ICommandHandler<SaveQuestionnaireCommand, Questionnaire>
{
    public async Task<Result<Questionnaire>> HandleAsync(SaveQuestionnaireCommand command, CancellationToken ct = default)
    {
        if (!await parents.IsGuardianAsync(command.StudentId, ct))
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        await EvaluationReads.LockAsync(db, command.EvaluationId, ct);
        if (await db.Evaluations.Include(e => e.Items).AsSplitQuery().SingleOrDefaultAsync(e => e.Id == command.EvaluationId && e.StudentId == command.StudentId, ct)
                is not { } e)
        {
            return DiagnosisErrors.EvaluationNotFound;
        }

        if (!e.ParentQuestionnaireOpen)
        {
            return DiagnosisErrors.QuestionnaireClosed;
        }

        DateTimeOffset now = clock.GetUtcNow();
        foreach (AnswerInput input in command.Answers)
        {
            if (e.Items.SingleOrDefault(i => i.Id == input.ItemId && i.IsActive && i.Respondent != Respondent.Staff) is not { } item)
            {
                return DiagnosisErrors.ItemNotFound;
            }

            if (input.ResultState is null)
            {
                item.AnswerParent(null);
                continue;
            }

            if (!Enums.TryParse(input.ResultState, out ResultState state) || !item.Fits(state, input.Score, input.Number)
                || (input.Note?.Length ?? 0) > EvaluationItem.NoteMaxLength)
            {
                return DiagnosisErrors.AnswerInvalid;
            }

            item.AnswerParent(new Answer(state, input.Score, input.Number, string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), parents.UserId, now));
        }

        await db.SaveChangesAsync(ct);
        return ChildQuestionnairesHandler.Map(e, await db.EvaluationTypes.AsNoTracking().SingleAsync(t => t.Id == e.TypeId, ct));
    }
}

/// <summary>E6: approved evaluations as far as the supervisor allowed: the summary, and with SummaryAndPoints the
/// weak points chosen for the IEP or monitoring.</summary>
internal sealed class ChildEvaluationsHandler(DiagnosisDbContext db, ParentAccess parents) : IQueryHandler<ChildEvaluationsQuery, IReadOnlyList<SharedEvaluation>>
{
    public async Task<Result<IReadOnlyList<SharedEvaluation>>> HandleAsync(ChildEvaluationsQuery query, CancellationToken ct = default)
    {
        if (!await parents.IsGuardianAsync(query.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        List<Evaluation> list = await db.Evaluations.AsNoTracking().Include(e => e.Items)
            .Where(e => e.StudentId == query.StudentId && e.Status == EvaluationStatus.Approved && e.ParentVisibility != ParentVisibility.None)
            .OrderByDescending(e => e.ApprovedAt).AsSplitQuery().ToListAsync(ct);
        Dictionary<Guid, EvaluationType> types = await db.EvaluationTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
        return list.Select(e => new SharedEvaluation(
            e.Id, types[e.TypeId].NameAr, types[e.TypeId].NameEn, e.ApprovedAt!.Value, e.ParentVisibility.ToString(), e.Summary,
            e.ParentVisibility != ParentVisibility.SummaryAndPoints
                ? []
                : [.. e.Items.Where(i => i.IsActive && i.IsWeak && i.Decision is WeakPointDecision.AddToIep or WeakPointDecision.Monitor).OrderBy(i => i.Priority ?? 9)
                    .Select(i => new SharedPoint(i.NameAr, i.NameEn, i.HeadingNameAr, i.HeadingNameEn, i.Staff?.Score, i.Staff?.Number, i.Unit,
                        i.Decision!.Value.ToString()))])).ToList();
    }
}

/// <summary>What the IEP module reads (E3, E5).</summary>
internal sealed class EvaluationReader(DiagnosisDbContext db, EvaluationWrites writes, IStudentDirectory students) : IEvaluationReader
{
    public async Task<ApprovedEvaluation?> GetApprovedAsync(Guid evaluationId, CancellationToken ct = default) =>
        Map(await db.Evaluations.AsNoTracking().Include(e => e.Items).Include(e => e.Sections).AsSplitQuery()
            .SingleOrDefaultAsync(e => e.Id == evaluationId && e.Status == EvaluationStatus.Approved, ct));

    public async Task<ApprovedEvaluation?> GetLatestApprovedInitialAsync(Guid studentId, CancellationToken ct = default) =>
        Map(await db.Evaluations.AsNoTracking().Include(e => e.Items).Include(e => e.Sections).AsSplitQuery()
            .Where(e => e.StudentId == studentId && e.Status == EvaluationStatus.Approved && e.Purpose == EvaluationPurpose.Initial)
            .OrderByDescending(e => e.ApprovedAt).FirstOrDefaultAsync(ct));

    public async Task<Guid?> StartReevaluationAsync(Guid studentId, string reason, CancellationToken ct = default)
    {
        if (await db.Evaluations.Where(e => e.StudentId == studentId && (e.Status == EvaluationStatus.InProgress || e.Status == EvaluationStatus.Submitted))
            .Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct) is { } open)
        {
            return open;
        }

        if ((await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return null;
        }

        if (await db.EvaluationTypes.AsNoTracking().FirstOrDefaultAsync(t => t.IsActive && t.Purpose == EvaluationPurpose.Review, ct) is not { } review)
        {
            return null;
        }

        Result<Evaluation> started = await writes.StartAsync(studentId, student.BranchId, review, reason, null, ct);
        if (started.IsFailure)
        {
            return null;
        }

        await db.SaveChangesAsync(ct);
        return started.Value!.Id;
    }

    private static ApprovedEvaluation? Map(Evaluation? e) =>
        e is null
            ? null
            : new ApprovedEvaluation(e.Id, e.StudentId, e.BranchId, e.TypeId, e.Purpose.ToString(), e.ApprovedAt!.Value, e.Summary, e.WeakBelow,
                [.. e.Items.Where(i => i.IsActive && i.IsWeak).Select(i =>
                {
                    EvaluationSection section = e.Sections.Single(s => s.Id == i.SectionId);
                    return new ApprovedWeakPoint(i.Id, i.SkillId, i.SkillRevision, section.DisciplineId, section.SubjectId, i.Staff?.Score, i.Staff?.Number, i.Unit,
                        i.Threshold, i.Decision?.ToString() ?? nameof(WeakPointDecision.NoAction), i.Priority, i.DecisionNote);
                })]);
}
