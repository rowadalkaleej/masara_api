using BuildingBlocks.Messaging;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;

namespace Diagnosis.Contracts.EducationalDiagnoses;

/// <summary>An item the Supervisor decides on, with its answer. <see cref="Type"/>, <see cref="Direction"/> and
/// <see cref="Answer"/> are as on a <see cref="SectionItem"/>. <see cref="Proposal"/>: null on a weak point that came with a
/// change of the line after the section was signed.</summary>
public sealed record ReviewItem(
    Guid ItemId, string NameAr, string NameEn, string Type, CatalogName SkillArea, UnitName? Unit, decimal? Target, string? Direction, int? Rating,
    decimal? Value, string? Answer, bool IsWeakPoint, Proposal? Proposal);

/// <summary>A signed section. <see cref="Items"/>: those with a proposal, by priority, and then the weak points without
/// one.</summary>
public sealed record ReviewSection(
    Guid SectionId, CatalogName Discipline, DiagnosisActor SignedBy, DateTimeOffset SignedAt, bool IsFromOutsideReport, string? Strengths, string? Needs,
    IReadOnlyList<ReviewItem> Items);

/// <summary>Everything a Supervisor decides on before they approve. <see cref="MedicalCategories"/>: those of the Current
/// medical diagnoses, a hint only. <see cref="Sections"/>: in the order they were picked. <see cref="Version"/> is that of the
/// diagnosis, to approve it with.</summary>
public sealed record DiagnosisReview(
    Guid Id, uint Version, DiagnosisStudent Student, int WeakPointLine, IReadOnlyList<CatalogName> MedicalCategories, IReadOnlyList<ReviewSection> Sections);

/// <summary>Of a Submitted diagnosis, for a Supervisor.</summary>
public sealed record GetDiagnosisReviewQuery(Guid Id) : IQuery<DiagnosisReview>;

/// <param name="Decision"><c>AddToIep</c>, <c>Monitor</c> or <c>NoAction</c>.</param>
/// <param name="Priority">From 1 to 999, as it was sent. Needed for a weak point, unless nothing is done about it.</param>
public sealed record DecisionInput(Guid? ItemId, string? Decision, decimal? Priority, string? Note, bool? IsNoteInternal);

/// <summary>Final: the decisions and the result are stored together, and nothing in the diagnosis changes after it.</summary>
/// <param name="CategoryId">An active medical category of the catalog.</param>
/// <param name="ReviewDate">Only with the outcome <c>UnderObservation</c>, from today on.</param>
/// <param name="Decisions">One for each item of the review.</param>
/// <param name="ExpectedVersion">Of the diagnosis that was reviewed. Needed, because an approval cannot be taken back.</param>
public sealed record ApproveEducationalDiagnosisCommand(
    Guid Id,
    Guid? CategoryId,
    string? Degree,
    string? Recommendations,
    string? Outcome,
    DateOnly? ReviewDate,
    IReadOnlyList<DecisionInput>? Decisions,
    uint? ExpectedVersion) : ICommand<EducationalDiagnosisItem>;
