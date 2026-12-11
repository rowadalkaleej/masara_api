using BuildingBlocks.Events;

namespace Diagnosis.Contracts;

// Outbox events of the Diagnosis module (plan A5–A7); the Notifications module turns them into messages.

// The section events carry the discipline's names (revision 2: disciplines are editable rows).

public sealed record EvaluationSectionAssigned(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EvaluationId, Guid StudentId, Guid AssigneeId, string DisciplineNameAr, string DisciplineNameEn)
    : IIntegrationEvent;

public sealed record EvaluationSectionReturned(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EvaluationId, Guid StudentId, Guid AssigneeId, string DisciplineNameAr, string DisciplineNameEn,
    string Reason) : IIntegrationEvent;

/// <summary>Every section is submitted: the evaluation waits for the supervisor's decisions.</summary>
public sealed record EvaluationSubmitted(Guid EventId, DateTimeOffset OccurredAtUtc, Guid EvaluationId, Guid StudentId, Guid? StartedBy) : IIntegrationEvent;

/// <summary>The supervisor approved the evaluation; the IEP module (next plan) starts from here.</summary>
public sealed record EvaluationApproved(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid EvaluationId, Guid StudentId, Guid BranchId, string Purpose, string ParentVisibility) : IIntegrationEvent;

/// <summary>Items for the parent were opened on a new evaluation (E1).</summary>
public sealed record ParentQuestionnaireOpened(Guid EventId, DateTimeOffset OccurredAtUtc, Guid EvaluationId, Guid StudentId) : IIntegrationEvent;

public sealed record SuspectedDiagnosisRecorded(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentDiagnosisId, Guid StudentId, Guid BranchId, string DiagnosisNameAr, string DiagnosisNameEn)
    : IIntegrationEvent;

/// <summary>A diagnosis's re-evaluation date or report validity falls within the reminder days (daily job).</summary>
public sealed record ReevaluationDue(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid StudentDiagnosisId, Guid StudentId, Guid BranchId, string DiagnosisNameAr, string DiagnosisNameEn,
    DateOnly DueOn) : IIntegrationEvent;

/// <summary>An approved evaluation's weak point, as the IEP module reads it.</summary>
public sealed record ApprovedWeakPoint(
    Guid ItemId, Guid SkillId, int SkillRevision, Guid DisciplineId, Guid? SubjectId, int? Score, decimal? Number, string? Unit, decimal? Target, string Decision,
    int? Priority, string? Note);

/// <summary>An approved evaluation as the IEP reads it; baselines are 0–10 scores against <see cref="WeakBelow"/>.</summary>
public sealed record ApprovedEvaluation(
    Guid Id, Guid StudentId, Guid BranchId, Guid TypeId, string Purpose, DateTimeOffset ApprovedAt, string? Summary, int WeakBelow,
    IReadOnlyList<ApprovedWeakPoint> WeakPoints);

/// <summary>What the IEP module (next plan) reads: approved evaluations (E3) and starting a re-evaluation (E5).</summary>
public interface IEvaluationReader
{
    Task<ApprovedEvaluation?> GetApprovedAsync(Guid evaluationId, CancellationToken ct = default);

    /// <summary>The latest approved Initial evaluation; an IEP needs one (E3).</summary>
    Task<ApprovedEvaluation?> GetLatestApprovedInitialAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>Starts an evaluation of the active Review type for an IEP review (E5); returns its id, or the open
    /// one's.</summary>
    Task<Guid?> StartReevaluationAsync(Guid studentId, string reason, CancellationToken ct = default);
}
