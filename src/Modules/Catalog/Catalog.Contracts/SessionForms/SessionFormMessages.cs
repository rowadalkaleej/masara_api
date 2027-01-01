using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.SessionForms;

/// <summary>The active session forms the offer has for the diagnoses and the category (the standard set, and those linked to
/// a diagnosis, to its category or to the given category), those of any of the disciplines, and the shared default form.
/// Each once: first the default, then by code. One link that matches is enough. A form is there with its latest version, and
/// not at all while it was never published.</summary>
public sealed record ListFittingSessionFormsQuery(Guid? CategoryId, IReadOnlyCollection<Guid> DiagnosisIds, IReadOnlyCollection<Guid> DisciplineIds)
    : IQuery<IReadOnlyList<SessionForm>>;

/// <param name="Discipline">Null on the shared default form only.</param>
/// <param name="Category">Set when the form is for one category; <paramref name="Diagnosis"/> is then null.</param>
/// <param name="Questions">In the order they are asked. Empty until the form has content.</param>
/// <param name="AgeRanges">From the youngest. None: the form fits every age.</param>
/// <param name="VersionNumber">The published version that the questions and the required attachments are of.</param>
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
    IReadOnlyList<LinkedAgeRange> AgeRanges,
    int VersionNumber);

/// <param name="Id">Stays the same when the question is edited or moved.</param>
/// <param name="Timing">One of <see cref="CatalogDefinitions.QuestionTimings"/>.</param>
public sealed record SessionFormQuestion(Guid Id, LocalizedText Text, string Timing, bool Required);

/// <param name="FileKind">One of <see cref="CatalogDefinitions.FileKinds"/>.</param>
public sealed record RequiredAttachment(Guid Id, string FileKind);

/// <summary>Makes the Draft of a session form its next version. The Draft is the entry itself: its questions and its required
/// attachments.</summary>
/// <param name="ReachesActiveIeps">Whether the Active IEPs ask it too, or only those that get the form from now on. There is no
/// default.</param>
/// <param name="ExpectedVersion">Of the entry that the caller saw. Without it nothing is published.</param>
public sealed record PublishSessionFormCommand(Guid Id, bool? ReachesActiveIeps, uint? ExpectedVersion) : ICommand<DefinitionDetails>;

/// <summary>Gives the Draft the questions and the required attachments of the latest version again.</summary>
/// <param name="ExpectedVersion">Without it nothing is discarded.</param>
public sealed record DiscardSessionFormDraftCommand(Guid Id, uint? ExpectedVersion) : ICommand<DefinitionDetails>;

/// <summary>Lets the Active IEPs ask the latest version, which was published for new IEPs only. There is no way back.</summary>
/// <param name="ExpectedVersion">Without it nothing is applied.</param>
public sealed record ApplySessionFormToActiveCommand(Guid Id, int Number, uint? ExpectedVersion) : ICommand<DefinitionDetails>;

/// <summary>How the Draft of a session form stands, and its versions.</summary>
public sealed record GetSessionFormVersionsQuery(Guid Id) : IQuery<SessionFormVersionsPage>;

/// <summary>The session forms whose Draft is not published, for a page that lists forms. One that is not among them is published as it
/// is.</summary>
public sealed record ListSessionFormDraftsQuery : IQuery<IReadOnlyList<SessionFormDraft>>;

/// <param name="IsPublished">False when the form was never published, so that no IEP gets it. Else it has changes since.</param>
public sealed record SessionFormDraft(Guid Id, bool IsPublished);

/// <param name="HasUnpublishedChanges">The Draft is not what the latest version has, or there is no version.</param>
/// <param name="ActiveIeps">How many Active IEPs have the form, whichever version they ask.</param>
/// <param name="Versions">The newest first. None: the form was never published.</param>
public sealed record SessionFormVersionsPage(bool HasUnpublishedChanges, int ActiveIeps, IReadOnlyList<SessionFormVersionItem> Versions);

/// <param name="PublishedBy">Null, like the name, when the system published it.</param>
/// <param name="ReachesActiveIeps">Since it was published, or since <paramref name="AppliedAt"/> when that is set.</param>
public sealed record SessionFormVersionItem(
    int Number,
    DateTimeOffset PublishedAt,
    Guid? PublishedBy,
    string? PublishedByName,
    string? PublishedByNameEn,
    bool ReachesActiveIeps,
    DateTimeOffset? AppliedAt,
    Guid? AppliedBy,
    string? AppliedByName,
    string? AppliedByNameEn,
    IReadOnlyList<SessionFormQuestion> Questions,
    IReadOnlyList<RequiredAttachment> RequiredAttachments);
