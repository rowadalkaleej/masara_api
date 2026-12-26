using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.MedicalDiagnoses;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure;

internal sealed class MedicalDiagnosisDirectory(CatalogDbContext db) : IMedicalDiagnosisDirectory
{
    public async Task<IReadOnlyList<OfferedMedicalDiagnosis>> KeepOfferedAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        List<ReferenceDefinition> diagnoses = await KeepActiveAsync(ids, CatalogDefinitions.MedicalDiagnosis, ct);
        var categories =
            (await KeepActiveAsync([.. diagnoses.Select(d => d.ParentId!.Value)], CatalogDefinitions.MedicalCategory, ct)).ToDictionary(c => c.Id);
        return [.. diagnoses.Where(d => categories.ContainsKey(d.ParentId!.Value))
            .Select(d => new OfferedMedicalDiagnosis(Name(d), Name(categories[d.ParentId!.Value]), Subtypes(d)))];
    }

    public async Task<IReadOnlyList<EntryName>> KeepOfferedCategoriesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        [.. (await KeepActiveAsync(ids, CatalogDefinitions.MedicalCategory, ct)).Select(Name)];

    private async Task<List<ReferenceDefinition>> KeepActiveAsync(IReadOnlyCollection<Guid> ids, string type, CancellationToken ct)
    {
        Guid[] wanted = [.. ids.Distinct()];
        await db.KeepDefinitionsAsync(wanted, ct);
        return await db.Definitions.AsNoTracking()
            .Where(d => wanted.Contains(d.Id) && d.Type == type && d.Status == DefinitionStatus.Active).ToListAsync(ct);
    }

    private static EntryName Name(ReferenceDefinition d) => new(d.Id, d.Code, d.NameAr, d.NameEn);

    private static MedicalSubtype[] Subtypes(ReferenceDefinition d) =>
        JsonNode.Parse(d.Attributes)?["subtypes"].Deserialize<MedicalSubtype[]>(JsonSerializerOptions.Web) ?? [];
}
