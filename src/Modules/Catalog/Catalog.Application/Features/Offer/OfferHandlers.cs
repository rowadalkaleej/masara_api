using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Application.Features.AgeRanges;
using Catalog.Application.Features.MedicalLinks;
using Catalog.Application.Features.StandardSet;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Catalog.Contracts.StandardSet;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.Offer;

internal sealed class GetOfferHandler(CatalogDbContext db) : IQueryHandler<GetOfferQuery, IReadOnlyList<OfferedEntry>>
{
    public async Task<Result<IReadOnlyList<OfferedEntry>>> HandleAsync(GetOfferQuery query, CancellationToken ct = default)
    {
        if (!CatalogDefinitions.StandardSetKinds.Contains(query.Type))
        {
            return Error.NotFound("catalog.offer.kind_not_offered", "Entries of this kind are not part of the offer.");
        }

        if (await OfferInput.CheckAsync(db, query.DiagnosisIds, query.CategoryId, ct) is { } error)
        {
            return error;
        }

        HashSet<Guid> linked = await MedicalLinkReader.LinkedToAsync(db, query.DiagnosisIds, query.CategoryId, ct);
        Guid[] ids = [.. linked];
        ILookup<string, StandardEntry> entries = await StandardEntries.ReadAsync(db, db.Definitions.AsNoTracking()
            .Where(d => d.Type == query.Type && (ids.Contains(d.Id) || db.StandardSetEntries.Any(e => e.DefinitionId == d.Id))), ct);
        ILookup<Guid, LinkedAgeRange> ageRanges = await AgeRangeReader.OfAsync(db, entries[query.Type].Select(e => e.Id), ct);
        return Result.Success<IReadOnlyList<OfferedEntry>>(
        [
            .. entries[query.Type].Where(e => e.IsEffectivelyActive).OrderByDescending(e => linked.Contains(e.Id))
                .Select(e => new OfferedEntry(e.Id, e.Code, e.NameAr, e.NameEn, e.ParentId, e.IsReviewed, e.Attributes, linked.Contains(e.Id), [.. ageRanges[e.Id]])),
        ]);
    }
}

internal sealed class ListRequiredSpecializationsHandler(CatalogDbContext db) : IQueryHandler<ListRequiredSpecializationsQuery, IReadOnlyList<EntryName>>
{
    public async Task<Result<IReadOnlyList<EntryName>>> HandleAsync(ListRequiredSpecializationsQuery query, CancellationToken ct = default)
    {
        if (await OfferInput.CheckAsync(db, query.DiagnosisIds, query.CategoryId, ct) is { } error)
        {
            return error;
        }

        Guid[] ids = [.. await MedicalLinkReader.LinkedToAsync(db, query.DiagnosisIds, query.CategoryId, ct)];
        return await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.Specialization && d.Status == DefinitionStatus.Active && ids.Contains(d.Id))
            .OrderBy(d => d.Code).Select(d => new EntryName(d.Id, d.Code, d.NameAr, d.NameEn)).ToListAsync(ct);
    }
}

internal static class OfferInput
{
    /// <summary>A wrong id would give a shorter offer that looks right, so it is an error.</summary>
    public static async Task<Error?> CheckAsync(CatalogDbContext db, IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, CancellationToken ct)
    {
        Guid[] diagnoses = [.. diagnosisIds.Distinct()];
        List<FieldError> errors = [];
        if (await db.Definitions.CountAsync(d => diagnoses.Contains(d.Id) && d.Type == CatalogDefinitions.MedicalDiagnosis, ct) != diagnoses.Length)
        {
            errors.Add(new("diagnoses", "validation.reference_not_found", "Give medical diagnoses of the catalog."));
        }

        if (categoryId is { } category && !await db.Definitions.AnyAsync(d => d.Id == category && d.Type == CatalogDefinitions.MedicalCategory, ct))
        {
            errors.Add(new("category", "validation.reference_not_found", "Give a medical category of the catalog."));
        }

        return errors.Count > 0 ? new ValidationError(errors) : null;
    }
}
