using BuildingBlocks.Messaging;

namespace Diagnosis.Contracts.Home;

// Role dashboards plan (plans/role-dashboards/implementation.md, A4): the Diagnosis part of the signed-in user's home.
// Every list holds only students the caller may see with the right that the task needs (DiagnosisAccess rules).

/// <summary>A student a task is about.</summary>
public sealed record HomeStudent(Guid Id, string StudentNumber, string NameAr, string? NameEn, Guid BranchId);

/// <summary>An evaluation whose sections are all in, waiting for the weak-point decisions and approval.</summary>
public sealed record HomeEvaluationToDecide(Guid EvaluationId, HomeStudent Student, string TypeNameAr, string TypeNameEn, int WeakPoints, DateTimeOffset SubmittedAt);

/// <summary>A suspected diagnosis (raised by a teacher, DX20) waiting to be verified.</summary>
public sealed record HomeSuspectedDiagnosis(Guid RecordId, HomeStudent Student, string DiagnosisNameAr, string DiagnosisNameEn, DateTimeOffset RecordedAt);

/// <summary>A confirmed diagnosis whose re-evaluation date or report validity falls within the reminder window.</summary>
public sealed record HomeDueRecord(Guid RecordId, HomeStudent Student, string DiagnosisNameAr, string DiagnosisNameEn, DateOnly DueOn, bool ReportExpires);

/// <summary>Evaluations of a branch where the caller may view them.</summary>
public sealed record HomeBranchEvaluations(Guid BranchId, int InProgress, int Submitted);

public sealed record DiagnosisHome(
    int MyOpenSections,
    int MyReturnedSections,
    int? CareTeamStudents,
    IReadOnlyList<HomeEvaluationToDecide> ToDecide,
    IReadOnlyList<HomeSuspectedDiagnosis> Suspected,
    IReadOnlyList<HomeDueRecord> Due,
    IReadOnlyList<HomeBranchEvaluations> Branches);

public sealed record GetDiagnosisHomeQuery : IQuery<DiagnosisHome>;
