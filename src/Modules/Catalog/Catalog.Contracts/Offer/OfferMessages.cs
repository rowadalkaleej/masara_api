using System.Text.Json;
using BuildingBlocks.Messaging;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.Offer;

/// <summary>What is offered for these medical diagnoses and this category: the active entries of one kind that are in the
/// standard set or linked to a diagnosis, to its category or to the given category. Each once, the linked ones first, then
/// by code. A later step picks from this list and from nothing else. An id that is no diagnosis or category is refused.</summary>
/// <param name="Type">One of <see cref="CatalogDefinitions.StandardSetKinds"/>.</param>
/// <param name="DiagnosisIds">Every medical diagnosis recorded for the student, with its report or without.</param>
/// <param name="CategoryId">The category recorded with the educational diagnosis.</param>
public sealed record GetOfferQuery(string Type, IReadOnlyCollection<Guid> DiagnosisIds, Guid? CategoryId) : IQuery<IReadOnlyList<OfferedEntry>>;

/// <summary>The offer for the module that picks from it.</summary>
public interface IOfferDirectory
{
    /// <summary>What <see cref="GetOfferQuery"/> gives for the same type, diagnoses and category, in the same order. An id that
    /// is no diagnosis or category offers nothing.</summary>
    /// <param name="disciplineId">Only the entries of this discipline, and those of no discipline.</param>
    Task<IReadOnlyList<OfferedEntry>> GetAsync(
        string type, IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, Guid? disciplineId = null, CancellationToken ct = default);

    /// <summary>The active objectives for these diagnoses and this category. An objective is in no standard set and linked to no
    /// diagnosis itself: it is offered by its skill items. Each once, those with a source diagnosis first, then by code.</summary>
    /// <param name="skillItemIds">The skill items that count beside the offered ones, active or not: those of an approved
    /// diagnosis.</param>
    Task<IReadOnlyList<OfferedObjective>> GetObjectivesAsync(
        IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct = default);
}

/// <param name="Objective">With its own target only: null for a quantity without one, whose default is that of
/// <paramref name="Quantity"/>.</param>
/// <param name="Quantity">Of the first linked skill item that is a quantity; null when none is.</param>
/// <param name="SkillItemIds">Every skill item it is linked to, also one that is not offered.</param>
/// <param name="SourceDiagnoses">The diagnoses that offer it, themselves or through their category, by code. The category that was
/// asked for comes last, and only when no diagnosis of it was. None: only the standard set or one of the given skill items offers
/// it.</param>
public sealed record OfferedObjective(
    SkillItemObjective Objective, SkillItemQuantity? Quantity, IReadOnlyList<Guid> SkillItemIds, IReadOnlyList<EntryName> SourceDiagnoses);

/// <param name="IsLinked">Linked to one of the diagnoses or to a category; false when it comes from the standard set only.</param>
/// <param name="AgeRanges">The Age ranges it is linked to, from the youngest, for the step to narrow the list to the student's.
/// None: it fits every age. A skill item is never linked to one, its own months are among its attributes.</param>
public sealed record OfferedEntry(
    Guid Id, string Code, string NameAr, string NameEn, Guid? ParentId, bool IsReviewed, JsonElement Attributes, bool IsLinked,
    IReadOnlyList<LinkedAgeRange> AgeRanges);

/// <summary>The active specializations the diagnoses, their categories and the given category require, each once, by code.
/// Information only: it limits no choice of people.</summary>
public sealed record ListRequiredSpecializationsQuery(IReadOnlyCollection<Guid> DiagnosisIds, Guid? CategoryId) : IQuery<IReadOnlyList<EntryName>>;

/// <summary>The same for a module that asks about many students at once.</summary>
public interface IRequiredSpecializationDirectory
{
    /// <summary>For each of these medical diagnoses and medical categories, active or not, the active specializations it
    /// requires, by code; a diagnosis with those of its category. An id that is neither is absent.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<EntryName>>> GetManyAsync(IReadOnlyCollection<Guid> medicalIds, CancellationToken ct = default);
}
