using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;

namespace Diagnosis.Contracts.EducationalDiagnoses;

/// <summary>An item of an approved diagnosis as it was answered. <see cref="Type"/>, <see cref="Direction"/> and
/// <see cref="Answer"/> are as on a <see cref="SectionItem"/>. <see cref="ScoredAt"/>: when the section was signed, null
/// without an answer that is a score. An item not assessed, above the student's age or without an answer is neither
/// <see cref="IsWeakPoint"/> nor <see cref="IsStrength"/>. <see cref="Decision"/>, <c>AddToIep</c>, <c>Monitor</c> or
/// <c>NoAction</c>, is the confirmed one; null on an item nothing was to be decided about.
/// <see cref="Checklist"/> is the one it came from, the last added when it is on several; null on an item that came from
/// none.</summary>
public sealed record ApprovedItem(
    Guid SkillItemId, string NameAr, string NameEn, string Type, CatalogName SkillArea, UnitName? Unit, decimal? Target, string? Direction, int? Rating,
    decimal? Value, string? Answer, DateTimeOffset? ScoredAt, bool IsWeakPoint, bool IsStrength, string? Decision, int? Priority,
    ApprovedChecklist? Checklist);

/// <summary>A checklist in the version the diagnosis used.</summary>
public sealed record ApprovedChecklist(Guid Id, int VersionNumber);

/// <param name="AuthorId">The user who signed it.</param>
/// <param name="Items">In the order of the section, with those nothing was decided about.</param>
public sealed record ApprovedSection(Guid Id, CatalogName Discipline, Guid AuthorId, string? Strengths, string? Needs, IReadOnlyList<ApprovedItem> Items);

/// <summary><see cref="Purpose"/>, <see cref="Outcome"/> and <see cref="Degree"/> are as on an
/// <see cref="EducationalDiagnosisItem"/>.</summary>
public sealed record ApprovedDiagnosis(
    Guid Id, Guid StudentId, string Purpose, string Outcome, CatalogName Category, string? Degree, DateOnly? ReviewDate, DateTimeOffset ApprovedAt,
    IReadOnlyList<ApprovedSection> Sections);

/// <summary>The approved diagnosis of a student that counts: the one approved last.</summary>
/// <param name="Outcome">As on a <see cref="DiagnosisResult"/>.</param>
/// <param name="IsAnotherOpen">Another diagnosis of the student is In progress or Submitted, while which no re-diagnosis is started.</param>
public sealed record LatestDiagnosis(Guid StudentId, Guid Id, string Outcome, bool IsAnotherOpen);

/// <summary>The approved diagnoses for the modules that build on them. An approved diagnosis never changes, so it is the same
/// whenever it is asked. No note is in it, internal or not. It checks no access: that is for the one who asks.</summary>
public interface IApprovedDiagnosisDirectory
{
    /// <summary>Those of the educational diagnoses that are approved.</summary>
    Task<IReadOnlyList<ApprovedDiagnosis>> GetAsync(IReadOnlyCollection<Guid> educationalDiagnosisIds, CancellationToken ct = default);

    /// <summary>One for each of the students who has an approved diagnosis.</summary>
    Task<IReadOnlyList<LatestDiagnosis>> GetLatestAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}
