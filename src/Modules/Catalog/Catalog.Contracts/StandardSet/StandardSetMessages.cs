using System.Text.Json;
using BuildingBlocks.Messaging;

namespace Catalog.Contracts.StandardSet;

/// <summary>The entries offered to every student, whatever their diagnoses, by entry kind.</summary>
public sealed record GetStandardSetQuery : IQuery<StandardSetPage>;

/// <summary>Adds an entry to the standard set or removes it. Doing it twice changes nothing.</summary>
public sealed record SetStandardEntryCommand(Guid EntryId, bool InStandardSet) : ICommand;

/// <summary>The skill items of a discipline that are in the standard set: what a diagnosis section starts from.</summary>
public sealed record ListStandardSkillItemsQuery(Guid DisciplineId) : IQuery<IReadOnlyList<StandardEntry>>;

/// <summary>Every kind that can be in the standard set, the empty ones included.</summary>
public sealed record StandardSetPage(IReadOnlyList<StandardSetKind> Kinds);

/// <summary>The marked entries of one kind, by code. <see cref="Segment"/> is the kind's route under <c>/catalog</c>.</summary>
public sealed record StandardSetKind(string Type, string Segment, IReadOnlyList<StandardEntry> Entries);

public sealed record StandardEntry(
    Guid Id, string Code, string NameAr, string NameEn, Guid? ParentId, bool IsActive, bool IsEffectivelyActive, bool IsReviewed, JsonElement Attributes);
