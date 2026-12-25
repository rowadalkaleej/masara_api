using System.Text.Json;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts;
using Catalog.Contracts.Offer;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Sections;

/// <summary>What the catalog offers for a student now. Only the Current medical diagnoses count. It is asked when something is
/// picked and never again for what a section holds.</summary>
internal sealed class OfferReads(
    DiagnosisDbContext db, IQueryHandler<GetOfferQuery, IReadOnlyList<OfferedEntry>> offer, IPickedEntryDirectory picked, IDefinitionDirectory definitions)
{
    /// <summary>The ones linked to a medical diagnosis first.</summary>
    public Task<IReadOnlyList<OfferedEntry>> DisciplinesAsync(Guid studentId, CancellationToken ct) =>
        OfAsync(CatalogDefinitions.Discipline, studentId, ct);

    public async Task<IReadOnlyList<PickedSkillItem>> ItemsAsync(Guid studentId, Guid disciplineId, CancellationToken ct)
    {
        OfferedEntry[] items = [.. (await OfAsync(CatalogDefinitions.SkillItem, studentId, ct)).Where(i => DisciplineOf(i) == disciplineId)];
        var areas = (await definitions.GetManyAsync(items.Select(i => i.ParentId!.Value), ct))
            .ToDictionary(a => a.Id, a => new PickedEntry(a.Id, a.Code, a.NameAr, a.NameEn));
        return [.. items.Select(i => ToItem(i, areas[i.ParentId!.Value]))];
    }

    /// <summary>The tools of the discipline, and those of no discipline.</summary>
    public async Task<IReadOnlyList<PickedEntry>> ToolsAsync(Guid studentId, Guid disciplineId, CancellationToken ct) =>
    [
        .. (await OfAsync(CatalogDefinitions.Tool, studentId, ct)).Where(t => DisciplineOf(t) is not { } of || of == disciplineId).Select(NameOf),
    ];

    /// <summary>Those of the ids whose entry was not deleted since the offer was read, and will not be before this is
    /// saved.</summary>
    public Task<IReadOnlySet<Guid>> KeepAsync(IEnumerable<Guid> ids, CancellationToken ct) => picked.KeepAsync([.. ids], ct);

    public static PickedEntry NameOf(OfferedEntry entry) => new(entry.Id, entry.Code, entry.NameAr, entry.NameEn);

    private async Task<IReadOnlyList<OfferedEntry>> OfAsync(string type, Guid studentId, CancellationToken ct)
    {
        List<Guid> current = await db.MedicalDiagnoses.AsNoTracking()
            .Where(d => d.StudentId == studentId && d.State == MedicalDiagnosisState.Current).Select(d => d.DiagnosisId).Distinct().ToListAsync(ct);
        Result<IReadOnlyList<OfferedEntry>> offered = await offer.HandleAsync(new GetOfferQuery(type, current, null), ct);

        // The catalog refuses only ids it does not know, and it deletes no medical diagnosis that is on a record.
        return offered.IsSuccess ? offered.Value! : throw new InvalidOperationException($"No offer: {offered.Error.Code}");
    }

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
