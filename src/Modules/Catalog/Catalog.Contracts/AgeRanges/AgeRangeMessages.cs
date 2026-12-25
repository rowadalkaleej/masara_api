using BuildingBlocks.Messaging;
using Catalog.Contracts.StandardSet;

namespace Catalog.Contracts.AgeRanges;

/// <summary>An Age range as read with an entry linked to it. An age is in it from <paramref name="StartMonths"/> up to
/// <paramref name="EndMonths"/>, the end not included.</summary>
/// <param name="IsActive">An inactive range keeps its links and is not given to a new IEP.</param>
public sealed record LinkedAgeRange(Guid Id, string Code, string NameAr, string NameEn, int StartMonths, int EndMonths, bool IsActive);

/// <summary>What is linked to one Age range, by entry kind.</summary>
public sealed record GetAgeRangeLinksQuery(Guid AgeRangeId) : IQuery<AgeRangeLinksPage>;

/// <summary>Marks an active IEP template linked to the Age range as its default. Doing it twice changes nothing. Answers with
/// the page after the change.</summary>
public sealed record SetDefaultTemplateCommand(Guid AgeRangeId, Guid TemplateId) : ICommand<AgeRangeLinksPage>;

/// <param name="DefaultTemplateId">The IEP template a new IEP of this range starts on: the marked one, else the one linked
/// first, among the active ones. Null when there is none: then it is the standard template.</param>
/// <param name="Kinds">Every kind that can be linked to Age ranges, the empty ones included.</param>
public sealed record AgeRangeLinksPage(Guid? DefaultTemplateId, IReadOnlyList<StandardSetKind> Kinds);
