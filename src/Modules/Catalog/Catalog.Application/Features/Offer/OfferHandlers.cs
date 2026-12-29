using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Application.Features.AgeRanges;
using Catalog.Application.Features.Entries;
using Catalog.Application.Features.MedicalLinks;
using Catalog.Application.Features.Objectives;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Entries;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Catalog.Domain;
using Catalog.Domain.SessionForms;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.Offer;

internal sealed class GetOfferHandler(CatalogDbContext db, IOfferDirectory offer) : IQueryHandler<GetOfferQuery, IReadOnlyList<OfferedEntry>>
{
    public async Task<Result<IReadOnlyList<OfferedEntry>>> HandleAsync(GetOfferQuery query, CancellationToken ct = default)
    {
        if (!CatalogDefinitions.StandardSetKinds.Contains(query.Type))
        {
            return CatalogErrors.KindNotOffered;
        }

        return await OfferInput.CheckAsync(db, query.DiagnosisIds, query.CategoryId, ct) is { } error
            ? error : Result.Success(await offer.GetAsync(query.Type, query.DiagnosisIds, query.CategoryId, ct: ct));
    }
}

internal sealed class OfferDirectory(CatalogDbContext db) : IOfferDirectory
{
    public async Task<IReadOnlyList<OfferedEntry>> GetAsync(
        string type, IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, Guid? disciplineId = null, CancellationToken ct = default)
    {
        HashSet<Guid> linked = await MedicalLinkReader.LinkedToAsync(db, diagnosisIds, categoryId, ct);
        Guid[] ids = [.. linked];
        IQueryable<ReferenceDefinition> wanted = db.Definitions.AsNoTracking()
            .Where(d => d.Type == type && (ids.Contains(d.Id) || db.StandardSetEntries.Any(e => e.DefinitionId == d.Id)));
        if (disciplineId is { } discipline)
        {
            string ofDiscipline = new JsonObject { [CatalogAttributes.Discipline] = discipline.ToString() }.ToJsonString();
            wanted = wanted.Where(d => EF.Functions.JsonContains(d.Attributes, ofDiscipline) || !EF.Functions.JsonExists(d.Attributes, CatalogAttributes.Discipline));
        }

        IReadOnlyList<CatalogEntry> entries = [.. (await CatalogEntries.ReadAsync(db, wanted, ct))[type]];
        if (type == CatalogDefinitions.SessionForm)
        {
            entries = await AsPublishedAsync(entries, ct);
        }

        ILookup<Guid, LinkedAgeRange> ageRanges = await AgeRangeReader.OfAsync(db, entries.Select(e => e.Id), ct);
        return
        [
            .. entries.Where(e => e.IsEffectivelyActive).OrderByDescending(e => linked.Contains(e.Id))
                .Select(e => new OfferedEntry(e.Id, e.Code, e.NameAr, e.NameEn, e.ParentId, e.IsReviewed, e.Attributes, linked.Contains(e.Id), [.. ageRanges[e.Id]])),
        ];
    }

    /// <summary>The session forms with what their latest version asks, without those that were never published.</summary>
    private async Task<IReadOnlyList<CatalogEntry>> AsPublishedAsync(IReadOnlyList<CatalogEntry> forms, CancellationToken ct)
    {
        Guid[] ids = [.. forms.Select(f => f.Id)];
        Dictionary<Guid, SessionFormVersion> latest = await db.LatestSessionFormVersions().AsNoTracking()
            .Where(v => ids.Contains(v.SessionFormId)).ToDictionaryAsync(v => v.SessionFormId, ct);
        return [.. forms.Where(f => latest.ContainsKey(f.Id)).Select(f => f with { Attributes = Published(f.Attributes, latest[f.Id]) })];

        static JsonElement Published(JsonElement attributes, SessionFormVersion version)
        {
            JsonObject published = DefinitionAttributes.Parse(attributes.GetRawText());
            SessionFormVersions.Restore(published, version);
            return JsonSerializer.SerializeToElement(published);
        }
    }

    public async Task<IReadOnlyList<OfferedObjective>> GetObjectivesAsync(
        IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, IReadOnlyCollection<Guid> skillItemIds, CancellationToken ct = default)
    {
        HashSet<Guid> counting = [.. (await GetAsync(CatalogDefinitions.SkillItem, diagnosisIds, categoryId, ct: ct)).Select(i => i.Id), .. skillItemIds];
        IReadOnlyList<LinkedObjective> objectives = await ObjectiveReader.LinkedToAsync(db, counting, ct);
        IReadOnlyList<(EntryName Medical, HashSet<Guid> Linked)> sources = await SourcesAsync(diagnosisIds, categoryId, ct);
        return
        [
            .. objectives.Select(o => new OfferedObjective(
                    o.Objective, o.QuantityOf(), o.SkillItemIds,
                    [.. sources.Where(s => o.SkillItemIds.Any(i => counting.Contains(i) && s.Linked.Contains(i))).Select(s => s.Medical)]))
                .OrderByDescending(o => o.SourceDiagnoses.Count > 0),
        ];
    }

    /// <summary>What each diagnosis is linked to, itself or through its category. The category comes last, and only when no
    /// diagnosis stands for it.</summary>
    private async Task<IReadOnlyList<(EntryName Medical, HashSet<Guid> Linked)>> SourcesAsync(
        IReadOnlyCollection<Guid> diagnosisIds, Guid? categoryId, CancellationToken ct)
    {
        Guid[] asked = [.. diagnosisIds, .. new[] { categoryId }.OfType<Guid>()];
        List<ReferenceDefinition> medical = await db.Definitions.AsNoTracking()
            .Where(d => asked.Contains(d.Id) && (d.Type == CatalogDefinitions.MedicalDiagnosis || d.Type == CatalogDefinitions.MedicalCategory))
            .OrderBy(d => d.Type == CatalogDefinitions.MedicalCategory).ThenBy(d => d.Code).ToListAsync(ct);
        ILookup<Guid, Guid> links = (await MedicalLinkReader.LinksAsync(db, [.. medical.SelectMany(MedicalLinkReader.WithCategory).Distinct()], ct))
            .ToLookup(l => l.MedicalId, l => l.EntryId);
        return
        [
            .. medical.Where(m => !medical.Any(d => d.ParentId == m.Id))
                .Select(m => (EntryReads.Name(m), MedicalLinkReader.WithCategory(m).SelectMany(id => links[id]).ToHashSet())),
        ];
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
