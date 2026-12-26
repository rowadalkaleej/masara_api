using BuildingBlocks.Messaging;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;

namespace Diagnosis.Contracts.GuardianView;

// What a guardian sees of their own child. These are types of their own, so that a field added for the staff never reaches a
// guardian by itself. What is hidden is left out, and nothing says that it is there.

public sealed record GuardianStudentFacts(string? NoorCategory, string? DisabilityCardNumber, DateOnly? DisabilityCardExpiry);

/// <summary>The codes are as on a <see cref="MedicalFileItem"/>.</summary>
public sealed record GuardianMedicalFile(Guid Id, string Kind, string FileName, string ContentType, long SizeBytes, DateTimeOffset AttachedAt);

/// <summary>The codes are as on a <see cref="MedicalDiagnosisItem"/>. The notes of the staff are not here.
/// <see cref="Files"/>: the oldest first.</summary>
public sealed record GuardianMedicalDiagnosis(
    Guid Id,
    CatalogName Diagnosis,
    CatalogName Category,
    SubtypeName? Subtype,
    string? Severity,
    DateOnly? DiagnosedOn,
    string? BodyType,
    string? BodyName,
    string? ProfessionalName,
    string? ReportNumber,
    DateOnly? ReportDate,
    string? Recommendations,
    string State,
    DateTimeOffset EnteredAt,
    IReadOnlyList<GuardianMedicalFile> Files);

public sealed record GuardianDiagnosisSummary(Guid Id, string Purpose, DateTimeOffset ApprovedAt);

/// <summary>The student information is always there. Both lists have the newest first. An educational diagnosis that is not
/// Approved is not mentioned.</summary>
public sealed record GuardianDiagnosisPage(
    DiagnosisStudent Student, GuardianStudentFacts Facts, IReadOnlyList<GuardianMedicalDiagnosis> MedicalDiagnoses,
    IReadOnlyList<GuardianDiagnosisSummary> EducationalDiagnoses);

/// <summary>A skill item with the answer of the school. The codes are as on a <see cref="SectionItem"/>.
/// <see cref="Decision"/>: the one confirmed at the approval, null on an item nothing was decided about. <see cref="Note"/> and
/// <see cref="DecisionNote"/> are null for an internal note, as when there is none.</summary>
public sealed record GuardianSectionItem(
    Guid Id,
    string NameAr,
    string NameEn,
    string Type,
    CatalogName SkillArea,
    UnitName? Unit,
    decimal? Target,
    string? Direction,
    int? Rating,
    decimal? Value,
    string? Answer,
    string? Note,
    bool IsWeakPoint,
    string? Decision,
    string? DecisionNote);

public sealed record GuardianChecklist(ChecklistName Name, IReadOnlyList<ChecklistSectionResult> Sections);

/// <summary>A section of an Approved diagnosis. <see cref="Note"/> is null for an internal note, as when there is none.</summary>
public sealed record GuardianSection(
    Guid Id,
    CatalogName Discipline,
    string? Strengths,
    string? Needs,
    string? Observations,
    string? Note,
    IReadOnlyList<ToolResultItem> Tools,
    IReadOnlyList<GuardianSectionItem> Items,
    IReadOnlyList<SkillAreaResult> SkillAreas,
    IReadOnlyList<GuardianChecklist> Checklists,
    IReadOnlyList<SectionRatingMeaning> RatingMeanings);

/// <summary>An Approved diagnosis that is not hidden, with the sections that are not. <see cref="Degree"/> and
/// <see cref="Outcome"/> are as on a <see cref="EducationalDiagnoses.DiagnosisResult"/>.</summary>
public sealed record GuardianDiagnosis(
    Guid Id,
    string Purpose,
    DateTimeOffset StartedAt,
    DateTimeOffset ApprovedAt,
    CatalogName Category,
    string? Degree,
    string? Recommendations,
    string Outcome,
    IReadOnlyList<GuardianSection> Sections);

public sealed record GetGuardianDiagnosisPageQuery(Guid StudentId) : IQuery<GuardianDiagnosisPage>;

public sealed record GetGuardianDiagnosisQuery(Guid StudentId, Guid EducationalDiagnosisId) : IQuery<GuardianDiagnosis>;

/// <summary>A command, because opening a file writes who opened it.</summary>
public sealed record OpenGuardianMedicalFileCommand(Guid StudentId, Guid FileId) : ICommand<MedicalFileContent>;

/// <summary>What a Supervisor hides from the guardian, and nothing finer.</summary>
public enum DiagnosisPart
{
    MedicalDiagnosis,
    MedicalFile,
    EducationalDiagnosis,
    Section,
}

/// <summary>Hides the part from the guardians or shows it again. It has no version: what is there already stays as it is.</summary>
public sealed record SetGuardianVisibilityCommand(DiagnosisPart Part, Guid Id, bool? IsHidden) : ICommand;

/// <summary>For the messages to the guardians, which must not lead to something they cannot see. It checks no access.</summary>
public interface IGuardianVisibility
{
    /// <summary>Those of the medical diagnoses, files, educational diagnoses and sections that the guardians with access see
    /// now.</summary>
    Task<IReadOnlySet<Guid>> GetShownAsync(IReadOnlyCollection<Guid> partIds, CancellationToken ct = default);

    /// <summary>Whether a Supervisor hides the diagnosis, in whatever state it is.</summary>
    Task<bool> IsHiddenAsync(Guid educationalDiagnosisId, CancellationToken ct = default);

    /// <summary>Whether the guardians are asked any parent item of the diagnosis now: not once it is closed, nor when all of
    /// them are hidden.</summary>
    Task<bool> AreQuestionsAskedAsync(Guid educationalDiagnosisId, CancellationToken ct = default);
}
