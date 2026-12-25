using BuildingBlocks.Definitions;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.Checklists;

public sealed record CreateChecklistCommand(ChecklistInput Input) : ICommand<ChecklistDetails>;

public sealed record UpdateChecklistCommand(Guid Id, ChecklistInput Input, uint? ExpectedVersion) : ICommand<ChecklistDetails>;

/// <summary>A checklist with the items of its current version.</summary>
public sealed record GetChecklistQuery(Guid Id) : IQuery<ChecklistDetails>;

/// <summary>Every version of a checklist, the newest first.</summary>
public sealed record ListChecklistVersionsQuery(Guid Id) : IQuery<IReadOnlyList<ChecklistVersionSummary>>;

/// <summary>One version by its number, the current one or an earlier one: what a diagnosis that started with it reads, and
/// a re-diagnosis that uses the same.</summary>
public sealed record GetChecklistVersionQuery(Guid Id, int Number) : IQuery<ChecklistVersionDetails>;

/// <summary>
/// A diagnosis started with a version of a checklist. The module that owns the diagnosis enqueues it on its outbox in the
/// transaction that starts the section. From then on the version never changes: the next hand edit makes a new one. Told
/// again, for the same diagnosis or another, the Catalog does nothing.
/// </summary>
public sealed record DiagnosisStartedWithChecklist(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ChecklistId, int Version) : IIntegrationEvent;

/// <summary>The hand form: the body of every other entry kind, and the items. All of them are sent, in the order of the
/// checklist; left out of an edit, they stay as they are.</summary>
public sealed record ChecklistInput : DefinitionInput
{
    public IReadOnlyList<ChecklistItemInput?>? Items { get; init; }
}

/// <summary>One item of a checklist, which is a skill item of the catalog.</summary>
/// <param name="Id">The skill item. None for a new one; one the checklist does not have yet is put on it.</param>
/// <param name="Section">Where the item is filled in.</param>
/// <param name="Type">One of <see cref="CatalogDefinitions.SkillItemTypes"/>; the unit, the target and the direction are
/// for a quantity.</param>
/// <param name="SkillArea">Where its result is counted.</param>
/// <param name="Goal">Becomes a goal of the skill area, one for the same text, with an objective written from the item.</param>
/// <param name="Subject">The Education subject of the goal, in the Academic domain only.</param>
/// <param name="Strategy">A teaching strategy, suggested on the objective, as is the home activity.</param>
public sealed record ChecklistItemInput(
    Guid? Id,
    LocalizedText? Section,
    LocalizedText? Name,
    string? Type,
    LocalizedText? Unit,
    decimal? Target,
    string? Direction,
    int? AgeFromMonths,
    int? AgeToMonths,
    Guid? SkillArea,
    LocalizedText? Goal,
    Guid? Subject,
    Guid? Strategy,
    LocalizedText? HomeActivity);

/// <summary>The entry as every kind is read, and what the checklist holds.</summary>
public sealed record ChecklistDetails : DefinitionDetails
{
    /// <param name="version">Changes with the entry or with any of its items.</param>
    public ChecklistDetails(DefinitionDetails entry, uint version, int currentVersion, bool currentVersionIsUsed, IReadOnlyList<ChecklistSection> sections)
        : base(entry)
    {
        Version = version;
        CurrentVersion = currentVersion;
        CurrentVersionIsUsed = currentVersionIsUsed;
        Sections = sections;
    }

    /// <summary>The number of the version that is read here and that a new diagnosis starts with.</summary>
    public int CurrentVersion { get; }

    /// <summary>Whether a diagnosis started with it, so that an edit makes a new version.</summary>
    public bool CurrentVersionIsUsed { get; }

    public IReadOnlyList<ChecklistSection> Sections { get; }
}

public sealed record ChecklistVersionSummary(
    int Number, bool IsCurrent, bool IsUsed, int ItemCount, DateTimeOffset CreatedAt, Guid? CreatedBy, string? CreatedByName);

/// <summary>A version with its own name, mastery rule, items, sections and skill areas.</summary>
public sealed record ChecklistVersionDetails(
    Guid ChecklistId,
    int Number,
    bool IsCurrent,
    bool IsUsed,
    DateTimeOffset CreatedAt,
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    EntryName Discipline,
    ChecklistMasteryRule MasteryRule,
    IReadOnlyList<ChecklistSection> Sections);

/// <summary>The items filled in together, in the order of the checklist.</summary>
public sealed record ChecklistSection(LocalizedText Name, IReadOnlyList<ChecklistItem> Items);

/// <param name="Id">The skill item.</param>
/// <param name="ObjectiveId">Null, like the goal and what is suggested with it, when the item has no goal.</param>
public sealed record ChecklistItem(
    Guid Id,
    LocalizedText Section,
    LocalizedText Name,
    string Type,
    LocalizedText? Unit,
    decimal? Target,
    string? Direction,
    int? AgeFromMonths,
    int? AgeToMonths,
    EntryName SkillArea,
    LocalizedText? Goal,
    Guid? GoalId,
    Guid? Subject,
    EntryName? Strategy,
    LocalizedText? HomeActivity,
    Guid? ObjectiveId);

/// <summary>Reach this percent in this many sessions, in a row or not.</summary>
public sealed record ChecklistMasteryRule(int Percent, int Sessions, bool Consecutive);
