using System.Text.Json;
using BuildingBlocks.Messaging;

namespace Catalog.Contracts.MedicalLinks;

/// <summary>What a medical category or diagnosis is linked to, by entry kind. A diagnosis has its own links and every link
/// of its category.</summary>
/// <param name="Type"><see cref="CatalogDefinitions.MedicalCategory"/> or <see cref="CatalogDefinitions.MedicalDiagnosis"/>.</param>
public sealed record GetMedicalLinksQuery(string Type, Guid Id) : IQuery<MedicalLinksPage>;

/// <summary>Links the category or diagnosis to an entry or removes the link. Doing it twice changes nothing. Answers with
/// the links after the change.</summary>
public sealed record SetMedicalLinkCommand(string Type, Guid Id, Guid EntryId, bool Linked) : ICommand<MedicalLinksPage>;

/// <param name="Kinds">Every kind of <see cref="CatalogDefinitions.MedicalLinkKinds"/>, the empty ones included.</param>
/// <param name="Warnings">The gaps of the category or diagnosis, as in the catalog gaps list.</param>
public sealed record MedicalLinksPage(IReadOnlyList<LinkedKind> Kinds, IReadOnlyList<string> Warnings);

/// <summary>The linked entries of one kind, by code. <see cref="Segment"/> is the kind's route under <c>/catalog</c>.</summary>
public sealed record LinkedKind(string Type, string Segment, IReadOnlyList<LinkedEntry> Entries);

/// <param name="IsInherited">The link is the category's: it is removed there, not on the diagnosis.</param>
public sealed record LinkedEntry(
    Guid Id, string Code, string NameAr, string NameEn, Guid? ParentId, bool IsActive, bool IsEffectivelyActive, bool IsReviewed, JsonElement Attributes,
    bool IsInherited);
