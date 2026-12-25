using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Application.Features.AgeRanges;
using Catalog.Application.Features.Entries;
using Catalog.Application.Features.MedicalLinks;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Entries;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Catalog.Domain;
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
            return CatalogErrors.KindNotOffered;
        }

        if (await OfferInput.CheckAsync(db, query.DiagnosisIds, query.CategoryId, ct) is { } error)
        {
            return error;
        }

        HashSet<Guid> linked = await MedicalLinkReader.LinkedToAsync(db, query.DiagnosisIds, query.CategoryId, ct);
        Guid[] ids = [.. linked];
        ILookup<string, CatalogEntry> entries = await CatalogEntries.ReadAsync(db, db.Definitions.AsNoTracking()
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

        return await RequiredSpecializationDirectory.ActiveAsync(
            db, await MedicalLinkReader.LinkedToAsync(db, query.DiagnosisIds, query.CategoryId, ct), ct);
    }
}

/// <summary>The rule of <see cref="ListRequiredSpecializationsQuery"/>, kept apart for each diagnosis and category.</summary>
internal sealed class RequiredSpecializationDirectory(CatalogDbContext db) : IRequiredSpecializationDirectory
{
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<EntryName>>> GetManyAsync(IReadOnlyCollection<Guid> medicalIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. medicalIds.Distinct()];
        List<ReferenceDefinition> medical = await db.Definitions.AsNoTracking()
            .Where(d => ids.Contains(d.Id) && (d.Type == CatalogDefinitions.MedicalDiagnosis || d.Type == CatalogDefinitions.MedicalCategory)).ToListAsync(ct);
        IReadOnlyList<MedicalLink> links = await MedicalLinkReader.LinksAsync(db, [.. medical.SelectMany(MedicalLinkReader.WithCategory).Distinct()], ct);
        List<EntryName> specializations = await ActiveAsync(db, links.Select(l => l.EntryId), ct);
        ILookup<Guid, Guid> linked = links.ToLookup(l => l.MedicalId, l => l.EntryId);
        return medical.ToDictionary(d => d.Id, d =>
        {
            HashSet<Guid> required = [.. MedicalLinkReader.WithCategory(d).SelectMany(id => linked[id])];
            return (IReadOnlyList<EntryName>)[.. specializations.Where(s => required.Contains(s.Id))];
        });
    }

    /// <summary>The active specializations among the linked entries, by code.</summary>
    public static Task<List<EntryName>> ActiveAsync(CatalogDbContext db, IEnumerable<Guid> linked, CancellationToken ct)
    {
        Guid[] ids = [.. linked.Distinct()];
        return db.Definitions.AsNoTracking()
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
