using System.Text.Json;
using BuildingBlocks.Messaging;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.Offer;

/// <summary>What is offered for these medical diagnoses and this category: the active entries of one kind that are in the
/// standard set or linked to a diagnosis, to its category or to the given category. Each once, the linked ones first, then
/// by code. A later step picks from this list and from nothing else. An id that is no diagnosis or category is refused.</summary>
/// <param name="Type">One of <see cref="CatalogDefinitions.StandardSetKinds"/>.</param>
/// <param name="DiagnosisIds">Every medical diagnosis recorded for the student, with its report or without.</param>
/// <param name="CategoryId">The category recorded with the educational diagnosis.</param>
public sealed record GetOfferQuery(string Type, IReadOnlyCollection<Guid> DiagnosisIds, Guid? CategoryId) : IQuery<IReadOnlyList<OfferedEntry>>;

/// <param name="IsLinked">Linked to one of the diagnoses or to a category; false when it comes from the standard set only.</param>
public sealed record OfferedEntry(
    Guid Id, string Code, string NameAr, string NameEn, Guid? ParentId, bool IsReviewed, JsonElement Attributes, bool IsLinked);

/// <summary>The active specializations the diagnoses, their categories and the given category require, each once, by code.
/// Information only: it limits no choice of people.</summary>
public sealed record ListRequiredSpecializationsQuery(IReadOnlyCollection<Guid> DiagnosisIds, Guid? CategoryId) : IQuery<IReadOnlyList<EntryName>>;
