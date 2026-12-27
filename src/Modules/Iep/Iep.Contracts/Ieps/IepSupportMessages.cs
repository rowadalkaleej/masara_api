using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

// ---- accommodations

/// <summary>A change to how the student is taught or tested, or to their classroom or tools.</summary>
/// <param name="Type"><c>Curriculum</c>, <c>TeachingMethod</c>, <c>ClassroomEnvironment</c>, <c>Homework</c>, <c>Tests</c> or
/// <c>AssistiveTechnology</c>.</param>
/// <param name="Subjects">The ones it applies to, by code. None when it is for all subjects.</param>
/// <param name="Suggestion">Null when a Supervisor added it.</param>
public sealed record IepAccommodationItem(
    Guid Id, IepEntry Accommodation, string Type, bool ForAllSubjects, IReadOnlyList<IepEntry> Subjects, string? Note, IepSuggestionItem? Suggestion);

/// <param name="Items">In the order of the six types, then by code.</param>
/// <param name="Suggested">Not part of the IEP: they wait for a Supervisor, or one rejected them.</param>
/// <param name="CanSuggest">The caller suggests one for this IEP, in the status it has now.</param>
public sealed record IepAccommodations(IReadOnlyList<IepAccommodationItem> Items, IReadOnlyList<IepAccommodationItem> Suggested, bool CanSuggest);

/// <param name="IsLinked">Linked to a diagnosis of the student or its category.</param>
/// <param name="AgeRanges">None: it is for every age.</param>
public sealed record OfferedIepAccommodation(
    Guid Id, string Code, string NameAr, string NameEn, string Type, bool IsLinked, IReadOnlyList<IepEntry> AgeRanges);

/// <summary>The linked ones come first in both lists.</summary>
/// <param name="Accommodations">Those for the Age range of the IEP and those for every age.</param>
/// <param name="OtherAges">The rest, which can be picked too.</param>
public sealed record IepAccommodationOffer(
    IReadOnlyList<OfferedIepAccommodation> Accommodations, IReadOnlyList<OfferedIepAccommodation> OtherAges, int OtherAgesCount);

/// <summary>For who may change the IEP or suggest something for it.</summary>
public sealed record GetIepAccommodationOfferQuery(Guid Id) : IQuery<IepAccommodationOffer>;

/// <summary>What is set on an accommodation, when it is added or suggested and with every change.</summary>
public interface IAccommodationValues
{
    bool? ForAllSubjects { get; }

    /// <summary>At least one, unless it is for all subjects; then none.</summary>
    IReadOnlyList<Guid>? SubjectIds { get; }

    string? Note { get; }
}

/// <summary>Of a new accommodation: it names the entry of the catalog too.</summary>
public interface INewAccommodationValues : IAccommodationValues
{
    Guid? AccommodationId { get; }
}

/// <summary>Adds one to a Draft or Active IEP, which has an entry once.</summary>
public sealed record AddIepAccommodationCommand(
    Guid Id, Guid? AccommodationId, bool? ForAllSubjects, IReadOnlyList<Guid>? SubjectIds, string? Note, uint? ExpectedVersion)
    : ICommand<IepItem>, INewAccommodationValues;

/// <param name="IepAccommodationId">The one of the IEP. It stays the same entry of the catalog.</param>
public sealed record ChangeIepAccommodationCommand(
    Guid Id, Guid IepAccommodationId, bool? ForAllSubjects, IReadOnlyList<Guid>? SubjectIds, string? Note, uint? ExpectedVersion)
    : ICommand<IepItem>, IAccommodationValues;

public sealed record RemoveIepAccommodationCommand(Guid Id, Guid IepAccommodationId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>By a care team member or a Supervisor. It is not part of the IEP until a Supervisor approves it.</summary>
public sealed record SuggestIepAccommodationCommand(
    Guid Id, Guid? AccommodationId, bool? ForAllSubjects, IReadOnlyList<Guid>? SubjectIds, string? Note, uint? ExpectedVersion)
    : ICommand<IepItem>, INewAccommodationValues;

// ---- placement

/// <summary>Where the student mainly learns.</summary>
/// <param name="Kind"><c>SpecialClass</c>, <c>ResourceRoom</c>, <c>PartialInclusion</c> or <c>FullInclusion</c>.</param>
/// <param name="PeriodsPerWeek">In the general class. Only of a partial inclusion, and optional there.</param>
/// <param name="SharedActivities">The subjects or activities shared with the general class; the same.</param>
public sealed record IepPlacementItem(string Kind, int? PeriodsPerWeek, string? SharedActivities);

/// <summary>The IEP has one placement: the new one takes the place of the one before, with both its fields.</summary>
public sealed record ChooseIepPlacementCommand(Guid Id, string? Kind, int? PeriodsPerWeek, string? SharedActivities, uint? ExpectedVersion)
    : ICommand<IepItem>;

// ---- session forms

/// <param name="AddedBy">Null when the system attached it to the new Draft.</param>
public sealed record IepSessionFormItem(Guid Id, IepEntry SessionForm, IepPerson? AddedBy, DateTimeOffset AddedAt);

/// <param name="Discipline">Null on the shared default form only.</param>
/// <param name="IsLinked">Linked to a diagnosis of the student or its category, or to a discipline that counts for them.</param>
/// <param name="AgeRanges">None: it is for every age.</param>
public sealed record OfferedIepSessionForm(
    Guid Id, string Code, string NameAr, string NameEn, IepEntry? Discipline, bool IsLinked, IReadOnlyList<IepEntry> AgeRanges);

/// <summary>The linked ones come first in both lists.</summary>
/// <param name="SessionForms">Those for the Age range of the IEP and those for every age.</param>
/// <param name="OtherAges">The rest, which can be picked too.</param>
public sealed record IepSessionFormOffer(
    IReadOnlyList<OfferedIepSessionForm> SessionForms, IReadOnlyList<OfferedIepSessionForm> OtherAges, int OtherAgesCount);

/// <summary>For who may change the IEP.</summary>
public sealed record GetIepSessionFormOfferQuery(Guid Id) : IQuery<IepSessionFormOffer>;

/// <param name="SessionFormId">The entry of the catalog. An IEP has it once.</param>
public sealed record AddIepSessionFormCommand(Guid Id, Guid? SessionFormId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="IepSessionFormId">The one of the IEP.</param>
public sealed record RemoveIepSessionFormCommand(Guid Id, Guid IepSessionFormId, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- the timetable of the regular class

/// <param name="ReplacedAt">Null for the one the IEP has now.</param>
public sealed record IepClassTimetable(
    Guid Id, string FileName, string ContentType, long SizeBytes, IepPerson AttachedBy, DateTimeOffset AttachedAt, DateTimeOffset? ReplacedAt);

/// <summary>Attaches the file. One that is there is replaced and stays as history.</summary>
public sealed record AttachClassTimetableCommand(Guid Id, string? FileName, byte[] Content, uint? ExpectedVersion) : ICommand<IepItem>
{
    public const int MaxBytes = 10 * 1024 * 1024;
}

public sealed record ClassTimetableFile(Stream Content, string ContentType, string FileName);

/// <summary>A command, because each opening is logged.</summary>
public sealed record OpenClassTimetableCommand(Guid Id, Guid ClassTimetableId) : ICommand<ClassTimetableFile>;

public sealed record ClassTimetableOpeningItem(IepPerson OpenedBy, DateTimeOffset OpenedAt);

/// <summary>Who opened this file, the newest first. For Supervisors.</summary>
public sealed record ListClassTimetableOpeningsQuery(Guid Id, Guid ClassTimetableId) : IQuery<IReadOnlyList<ClassTimetableOpeningItem>>;
