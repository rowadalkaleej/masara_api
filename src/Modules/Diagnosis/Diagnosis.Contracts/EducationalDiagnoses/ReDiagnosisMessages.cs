using BuildingBlocks.Messaging;
using Diagnosis.Contracts.Sections;

namespace Diagnosis.Contracts.EducationalDiagnoses;

/// <summary>What the student's page says of a re-diagnosis. <see cref="CanStart"/>: the caller is a Supervisor, the student an
/// applicant or enrolled, and no diagnosis is In progress or Submitted. <see cref="DueOn"/>: when the
/// Supervisors are reminded to start one, with who set it and when; nothing starts by itself. <see cref="Version"/> is the <c>If-Match</c> token, null while no date was ever set.</summary>
public sealed record ReDiagnosisPlan(bool CanStart, DateOnly? DueOn, DiagnosisActor? SetBy, DateTimeOffset? SetAt, uint? Version);

/// <param name="DueOn">Today or later; null takes the date back.</param>
public sealed record SetReDiagnosisDueDateCommand(Guid StudentId, DateOnly? DueOn, uint? ExpectedVersion) : ICommand<ReDiagnosisPlan>;

/// <summary>What a Supervisor chooses from before they start a re-diagnosis. <see cref="FromDiagnosisId"/>: the last approved
/// diagnosis. <see cref="OpenDiagnosisId"/>: the one that is In progress or Submitted, while which none is started.
/// <see cref="HasHiddenSections"/>: a section of the last approved one is hidden from the guardian, and stays hidden in the new
/// one.</summary>
public sealed record ReDiagnosisOptions(
    Guid FromDiagnosisId, DateTimeOffset ApprovedAt, IReadOnlyList<ReDiagnosisChecklist> Checklists, Guid? OpenDiagnosisId, bool HasHiddenSections);

/// <summary>A checklist of that diagnosis, with the name it had there. <see cref="NewerVersion"/>: the one the catalog has now,
/// null when that is the used one.</summary>
public sealed record ReDiagnosisChecklist(Guid ChecklistId, ChecklistName Name, int UsedVersion, int? NewerVersion);

public sealed record GetReDiagnosisOptionsQuery(Guid StudentId) : IQuery<ReDiagnosisOptions>;

/// <summary>Starts a re-diagnosis from the last approved diagnosis of the student: its sections with their items and
/// checklists, unanswered.</summary>
/// <param name="UseNewVersionOf">The checklists to take in the version the catalog has now; the others keep the version they
/// had.</param>
public sealed record StartReDiagnosisCommand(Guid StudentId, IReadOnlyList<Guid>? UseNewVersionOf) : ICommand<EducationalDiagnosisItem>;
