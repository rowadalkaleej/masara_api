using BuildingBlocks.Messaging;
using Catalog.Contracts.Entries;

namespace Catalog.Contracts.StandardSet;

/// <summary>The entries offered to every student, whatever their diagnoses, by entry kind.</summary>
public sealed record GetStandardSetQuery : IQuery<StandardSetPage>;

/// <summary>Adds an entry to the standard set or removes it. Doing it twice changes nothing.</summary>
public sealed record SetStandardEntryCommand(Guid EntryId, bool InStandardSet) : ICommand;

/// <summary>The skill items of a discipline that are in the standard set and in use: what a diagnosis section starts from. One
/// that is inactive, or under an inactive skill area or domain, is only on the page of the standard set.</summary>
public sealed record ListStandardSkillItemsQuery(Guid DisciplineId) : IQuery<IReadOnlyList<CatalogEntry>>;

/// <summary>Every kind that can be in the standard set, the empty ones included.</summary>
public sealed record StandardSetPage(IReadOnlyList<CatalogEntryKind> Kinds);
