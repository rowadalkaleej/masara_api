using BuildingBlocks.Messaging;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.SessionForms;

/// <summary>The active session forms the offer has for the diagnoses and the category (the standard set, and those linked to
/// a diagnosis, to its category or to the given category), those of any of the disciplines, and the shared default form.
/// Each once: first the default, then by code. One link that matches is enough.</summary>
public sealed record ListFittingSessionFormsQuery(Guid? CategoryId, IReadOnlyCollection<Guid> DiagnosisIds, IReadOnlyCollection<Guid> DisciplineIds)
    : IQuery<IReadOnlyList<SessionForm>>;

/// <param name="Discipline">Null on the shared default form only.</param>
/// <param name="Category">Set when the form is for one category; <paramref name="Diagnosis"/> is then null.</param>
/// <param name="Questions">In the order they are asked. Empty until the form has content.</param>
/// <param name="AgeRanges">From the youngest. None: the form fits every age.</param>
public sealed record SessionForm(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    bool IsSharedDefault,
    EntryName? Discipline,
    EntryName? Category,
    EntryName? Diagnosis,
    IReadOnlyList<SessionFormQuestion> Questions,
    IReadOnlyList<RequiredAttachment> RequiredAttachments,
    bool IsReviewed,
    IReadOnlyList<LinkedAgeRange> AgeRanges);

/// <param name="Id">Stays the same when the question is edited or moved.</param>
/// <param name="Timing">One of <see cref="CatalogDefinitions.QuestionTimings"/>.</param>
public sealed record SessionFormQuestion(Guid Id, LocalizedText Text, string Timing, bool Required);

/// <param name="FileKind">One of <see cref="CatalogDefinitions.FileKinds"/>.</param>
public sealed record RequiredAttachment(Guid Id, string FileKind);
