using System.Text.Json;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;

namespace Diagnosis.Application.Features.Sections;

/// <summary>What the catalog offers for a student now. It is asked when something is picked and never again for what a section
/// holds.</summary>
internal sealed class OfferReads(
    CatalogBasisReads basis, IOfferDirectory offer, IPickedEntryDirectory picked, IDefinitionDirectory definitions)
{
    /// <summary>The linked ones first.</summary>
    public async Task<IReadOnlyList<OfferedEntry>> DisciplinesAsync(Guid studentId, CancellationToken ct) =>
        await OfAsync(CatalogDefinitions.Discipline, await basis.OfAsync(studentId, ct), null, ct);

    /// <summary>One discipline with its items, null when it is not offered.</summary>
    public async Task<(PickedEntry Discipline, IReadOnlyList<PickedSkillItem> Items)?> DisciplineAsync(Guid studentId, Guid disciplineId, CancellationToken ct)
    {
        CatalogBasis counts = await basis.OfAsync(studentId, ct);
        return (await OfAsync(CatalogDefinitions.Discipline, counts, null, ct)).SingleOrDefault(d => d.Id == disciplineId) is { } discipline
            ? (NameOf(discipline), await ItemsAsync(counts, disciplineId, ct)) : null;
    }

    public async Task<IReadOnlyList<PickedSkillItem>> ItemsAsync(Guid studentId, Guid disciplineId, CancellationToken ct) =>
        await ItemsAsync(await basis.OfAsync(studentId, ct), disciplineId, ct);

    private async Task<IReadOnlyList<PickedSkillItem>> ItemsAsync(CatalogBasis counts, Guid disciplineId, CancellationToken ct) =>
        await ToItemsAsync([.. (await OfAsync(CatalogDefinitions.SkillItem, counts, disciplineId, ct)).Where(i => DisciplineOf(i) is not null)], ct);

    /// <summary>Those linked to one of these medical diagnoses, or to its category. What only the standard set offers is not
    /// among them.</summary>
    public async Task<IReadOnlyList<OfferedEntry>> LinkedDisciplinesAsync(IReadOnlyList<Guid> diagnosisIds, CancellationToken ct) =>
        [.. (await OfAsync(CatalogDefinitions.Discipline, new CatalogBasis(diagnosisIds, null), null, ct)).Where(d => d.IsLinked)];

    /// <summary>The same for the skill items, by their discipline.</summary>
    public async Task<ILookup<Guid, PickedSkillItem>> LinkedItemsAsync(IReadOnlyList<Guid> diagnosisIds, CancellationToken ct)
    {
        OfferedEntry[] linked =
            [.. (await OfAsync(CatalogDefinitions.SkillItem, new CatalogBasis(diagnosisIds, null), null, ct)).Where(i => i.IsLinked && DisciplineOf(i) is not null)];
        return linked.Zip(await ToItemsAsync(linked, ct)).ToLookup(i => DisciplineOf(i.First)!.Value, i => i.Second);
    }

    private async Task<IReadOnlyList<PickedSkillItem>> ToItemsAsync(OfferedEntry[] items, CancellationToken ct)
    {
        var areas = (await definitions.GetManyAsync(items.Select(i => i.ParentId!.Value), ct))
            .ToDictionary(a => a.Id, a => new PickedEntry(a.Id, a.Code, a.NameAr, a.NameEn));
        return [.. items.Select(i => ToItem(i, areas[i.ParentId!.Value]))];
    }

    /// <summary>The tools of the discipline, and those of no discipline.</summary>
    public async Task<IReadOnlyList<PickedEntry>> ToolsAsync(Guid studentId, Guid disciplineId, CancellationToken ct) =>
        [.. (await OfAsync(CatalogDefinitions.Tool, await basis.OfAsync(studentId, ct), disciplineId, ct)).Select(NameOf)];

    /// <summary>Those of the ids whose entry was not deleted since the offer was read, and will not be before this is
    /// saved.</summary>
    public Task<IReadOnlySet<Guid>> KeepAsync(IEnumerable<Guid> ids, CancellationToken ct) => picked.KeepAsync([.. ids], ct);

    public static PickedEntry NameOf(OfferedEntry entry) => new(entry.Id, entry.Code, entry.NameAr, entry.NameEn);

    private Task<IReadOnlyList<OfferedEntry>> OfAsync(string type, CatalogBasis counts, Guid? disciplineId, CancellationToken ct) =>
        offer.GetAsync(type, counts.DiagnosisIds, counts.CategoryId, disciplineId, ct);

    private static Guid? DisciplineOf(OfferedEntry entry) =>
        Attribute(entry, CatalogAttributes.Discipline) is { } discipline ? discipline.GetGuid() : null;

    private static PickedSkillItem ToItem(OfferedEntry entry, PickedEntry skillArea)
    {
        SkillItemType type = Enum.Parse<SkillItemType>(Attribute(entry, CatalogAttributes.Type)!.Value.GetString()!);
        JsonElement? unit = Attribute(entry, CatalogAttributes.Unit);
        QuantityMeasure? quantity = type != SkillItemType.Quantity ? null : new QuantityMeasure(
            Part(unit, "ar"), Part(unit, "en"), Attribute(entry, CatalogAttributes.Target)!.Value.GetDecimal(),
            Enum.Parse<QuantityDirection>(Attribute(entry, CatalogAttributes.Direction)!.Value.GetString()!));
        return new PickedSkillItem(
            entry.Id, entry.NameAr, entry.NameEn, type, quantity, skillArea,
            Attribute(entry, CatalogAttributes.AgeFromMonths)?.GetInt32(), Attribute(entry, CatalogAttributes.AgeToMonths)?.GetInt32());

        static string? Part(JsonElement? unit, string language) =>
            unit is { ValueKind: JsonValueKind.Object } names && names.TryGetProperty(language, out JsonElement name) ? name.GetString() : null;
    }

    private static JsonElement? Attribute(OfferedEntry entry, string name) =>
        entry.Attributes.ValueKind == JsonValueKind.Object && entry.Attributes.TryGetProperty(name, out JsonElement value)
            && value.ValueKind != JsonValueKind.Null ? value : null;
}
