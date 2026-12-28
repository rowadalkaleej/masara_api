using BuildingBlocks.Messaging;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;

namespace Diagnosis.Contracts.GuardianView;

/// <summary>What a guardian answered, for information only: no score, weak point or percentage comes from it.
/// <see cref="Answer"/>, on a yes or no item: <c>Yes</c>, <c>No</c> or null. <see cref="AnsweredBy"/> is null for a guardian whose account was erased
/// since.</summary>
public sealed record ParentAnswer(int? Rating, decimal? Value, string? Answer, string? Note, DiagnosisActor? AnsweredBy, DateTimeOffset AnsweredAt);

/// <summary>A skill item of a section, as a parent item. <see cref="Answer"/> stays when the item is no longer chosen.</summary>
public sealed record ParentItemEntry(
    Guid ItemId, Guid SectionId, CatalogName Discipline, string NameAr, string NameEn, string Type, UnitName? Unit, bool IsChosen, ParentAnswer? Answer);

/// <summary>The parent items of an educational diagnosis for the staff. <see cref="IsOn"/>: at least one is chosen.
/// <see cref="CanChoose"/>: the caller is a Supervisor of the student and the diagnosis is neither approved nor cancelled.
/// <see cref="AskedBy"/>: who chose them last, null while they are off. <see cref="Items"/>: every item of every section for the
/// one who can choose, for the others those that are chosen or answered. <see cref="Version"/> is the <c>If-Match</c> token, 0
/// until something was chosen; an answer of a guardian changes it too.</summary>
public sealed record ParentItems(
    bool IsOn, bool CanChoose, DiagnosisActor? AskedBy, DateTimeOffset? AskedAt, IReadOnlyList<ParentItemEntry> Items, uint Version);

public sealed record GetParentItemsQuery(Guid EducationalDiagnosisId) : IQuery<ParentItems>;

/// <param name="ItemIds">The items of the sections the guardians are asked about from now on. None turns the parent items
/// off.</param>
public sealed record ChooseParentItemsCommand(Guid EducationalDiagnosisId, IReadOnlyList<Guid>? ItemIds, uint? ExpectedVersion) : ICommand<ParentItems>;

/// <summary>An item the guardian is asked about, with the answer the guardians share. It does not say what the school
/// answered, nor which discipline asks.</summary>
public sealed record AskedParentItem(
    Guid ItemId, string NameAr, string NameEn, string Type, UnitName? Unit, int? Rating, decimal? Value, string? Answer, string? Note);

/// <summary>What the guardians are asked in an open educational diagnosis. <see cref="Version"/> is the <c>If-Match</c>
/// token.</summary>
public sealed record AskedParentItems(
    Guid EducationalDiagnosisId, IReadOnlyList<AskedParentItem> Items, IReadOnlyList<SectionRatingMeaning> RatingMeanings, uint Version);

/// <summary>Of the open educational diagnoses of the caller's child; empty when nothing is asked.</summary>
public sealed record ListAskedParentItemsQuery(Guid StudentId) : IQuery<IReadOnlyList<AskedParentItems>>;

/// <param name="Rating">As it was sent: half a point is refused, not rounded.</param>
/// <param name="Answer"><c>Yes</c> or <c>No</c>, on a yes or no item.</param>
public sealed record ParentAnswerInput(Guid? ItemId, decimal? Rating, decimal? Value, string? Answer, string? Note);

/// <summary>An item that is not among the answers keeps its answer, and one with nothing in it loses it.</summary>
public sealed record AnswerParentItemsCommand(
    Guid StudentId, Guid EducationalDiagnosisId, IReadOnlyList<ParentAnswerInput>? Answers, uint? ExpectedVersion) : ICommand<AskedParentItems>;

/// <param name="ItemCount">The items asked about that no guardian has answered.</param>
public sealed record ChildToAnswerFor(Guid StudentId, int ItemCount);

/// <summary>The caller's children with items to answer.</summary>
public sealed record ListChildrenToAnswerForQuery : IQuery<IReadOnlyList<ChildToAnswerFor>>;
