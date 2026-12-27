using BuildingBlocks.Messaging;
using Catalog.Contracts.AgeRanges;

namespace Catalog.Contracts.Objectives;

/// <summary>Every active objective linked to a skill item, by code: what a weak point is offered. Empty when none is
/// linked; the platform never writes one by itself.</summary>
public sealed record ListSkillItemObjectivesQuery(Guid SkillItemId) : IQuery<IReadOnlyList<SkillItemObjective>>;

/// <param name="Target">The objective's own target, or for a quantity without one the target of the skill item asked for.
/// Null only when no linked skill item is a quantity any more.</param>
/// <param name="MasteryRule">Null when the objective carries none: the IEP then uses the rule of its IEP template.</param>
/// <param name="SuggestedStrategy">Null when none is suggested, or when the one suggested is no longer active.</param>
/// <param name="AgeRanges">From the youngest. None: the objective fits every age.</param>
public sealed record SkillItemObjective(
    Guid Id,
    string Code,
    ObjectiveGoal Goal,
    LocalizedText Performance,
    LocalizedText Condition,
    LocalizedText Criterion,
    string MeasurementType,
    decimal? Target,
    MasteryRule? MasteryRule,
    EntryName? SuggestedStrategy,
    LocalizedText? SuggestedFamilyActivity,
    bool IsReviewed,
    IReadOnlyList<LinkedAgeRange> AgeRanges);

/// <param name="SubjectId">The Education subject, on a goal of the Academic domain.</param>
public sealed record ObjectiveGoal(Guid Id, string Code, string NameAr, string NameEn, EntryName Domain, Guid? SubjectId);

/// <summary>How a skill item that is a quantity is measured.</summary>
/// <param name="Direction">One of <see cref="CatalogDefinitions.Directions"/>.</param>
public sealed record SkillItemQuantity(LocalizedText Unit, string Direction, decimal Target);

public sealed record EntryName(Guid Id, string Code, string NameAr, string NameEn);

public sealed record LocalizedText(string? Ar, string? En);

/// <summary>Reach the target in this many sessions, in a row or not.</summary>
public sealed record MasteryRule(int Sessions, bool Consecutive);
