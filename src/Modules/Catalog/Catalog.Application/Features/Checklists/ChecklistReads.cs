using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;
using Catalog.Domain.Checklists;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Application.Features.Checklists;

/// <summary>What a version stores of one item: what the skill item itself does not say.</summary>
/// <param name="Objective">The objective made from the item, while the item has a goal.</param>
internal sealed record ChecklistItemRef(LocalizedText Section, Guid SkillItem, Guid? Objective);

/// <param name="Stamp">Grows with a change to the version or to any entry its items are read from.</param>
internal sealed record ChecklistContent(IReadOnlyList<ChecklistItem> Items, uint Stamp);

/// <summary>A whole version, as it is stored once a diagnosis started with it.</summary>
internal sealed record ChecklistSnapshot(
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    EntryName Discipline,
    ChecklistMasteryRule MasteryRule,
    IReadOnlyList<ChecklistItem> Items);

internal static class ChecklistReads
{
    public static string Serialize(IReadOnlyList<ChecklistItemRef> items) => JsonSerializer.Serialize(items, JsonSerializerOptions.Web);

    public static IReadOnlyList<ChecklistItemRef> ItemsOf(ChecklistVersion version) =>
        JsonSerializer.Deserialize<IReadOnlyList<ChecklistItemRef>>(version.Items, JsonSerializerOptions.Web)!;

    public static async Task<ChecklistContent> ReadAsync(CatalogDbContext db, ChecklistVersion version, CancellationToken ct)
    {
        if (Frozen(version) is { } frozen)
        {
            return new ChecklistContent(frozen.Items, version.Version);
        }

        (IReadOnlyList<ChecklistItem> items, uint stamp) = await ReadItemsAsync(db, ItemsOf(version), ct);
        return new ChecklistContent(items, Math.Max(stamp, version.Version));
    }

    /// <summary>The version with its own name, discipline and mastery rule. Only the current one can still be open, so its
    /// are the ones of the checklist today.</summary>
    public static async Task<ChecklistSnapshot> SnapshotAsync(CatalogDbContext db, ChecklistVersion version, CancellationToken ct)
    {
        if (Frozen(version) is { } frozen)
        {
            return frozen;
        }

        ReferenceDefinition checklist = await db.Definitions.AsNoTracking().FirstAsync(d => d.Id == version.ChecklistId, ct);
        JsonObject attributes = DefinitionAttributes.Parse(checklist.Attributes);
        Guid discipline = IdOf(attributes, "discipline")!.Value;
        return new ChecklistSnapshot(
            checklist.NameAr, checklist.NameEn, checklist.DescriptionAr, checklist.DescriptionEn,
            Name(await db.Definitions.AsNoTracking().FirstAsync(d => d.Id == discipline, ct)),
            attributes["masteryRule"].Deserialize<ChecklistMasteryRule>(JsonSerializerOptions.Web)!,
            (await ReadItemsAsync(db, ItemsOf(version), ct)).Items);
    }

    /// <summary>The items as the catalog has them today.</summary>
    public static async Task<(IReadOnlyList<ChecklistItem> Items, uint Stamp)> ReadItemsAsync(
        CatalogDbContext db, IReadOnlyList<ChecklistItemRef> refs, CancellationToken ct)
    {
        Dictionary<Guid, ReferenceDefinition> skillItems = await ByIdAsync(db, refs.Select(r => r.SkillItem), ct);
        Dictionary<Guid, ReferenceDefinition> areas = await ByIdAsync(db, skillItems.Values.Select(i => i.ParentId!.Value), ct);
        Dictionary<Guid, ReferenceDefinition> objectives = await ByIdAsync(db, refs.Select(r => r.Objective).OfType<Guid>(), ct);
        Dictionary<Guid, ReferenceDefinition> goals = await ByIdAsync(db, objectives.Values.Select(o => o.ParentId!.Value), ct);
        Dictionary<Guid, ReferenceDefinition> strategies = await ByIdAsync(db,
            objectives.Values.Select(o => IdOf(DefinitionAttributes.Parse(o.Attributes), "suggestedStrategy")).OfType<Guid>(), ct);
        uint stamp = new[] { skillItems, areas, objectives, goals, strategies }
            .SelectMany(d => d.Values).Select(d => d.Version).DefaultIfEmpty().Max();
        return ([.. refs.Select(Read)], stamp);

        ChecklistItem Read(ChecklistItemRef item)
        {
            ReferenceDefinition skillItem = skillItems[item.SkillItem];
            JsonObject measured = DefinitionAttributes.Parse(skillItem.Attributes);
            ReferenceDefinition? objective = item.Objective is { } id ? objectives[id] : null;
            ReferenceDefinition? goal = objective is null ? null : goals[objective.ParentId!.Value];
            JsonObject suggested = DefinitionAttributes.Parse(objective?.Attributes ?? string.Empty);
            return new ChecklistItem(
                skillItem.Id,
                item.Section,
                new LocalizedText(skillItem.NameAr, skillItem.NameEn),
                measured["type"]!.GetValue<string>(),
                Text(measured, "unit"),
                measured["target"]?.GetValue<decimal>(),
                measured["direction"]?.GetValue<string>(),
                measured["ageFromMonths"]?.GetValue<int>(),
                measured["ageToMonths"]?.GetValue<int>(),
                Name(areas[skillItem.ParentId!.Value]),
                goal is null ? null : new LocalizedText(goal.NameAr, goal.NameEn),
                goal?.Id,
                goal is null ? null : IdOf(DefinitionAttributes.Parse(goal.Attributes), "subject"),
                IdOf(suggested, "suggestedStrategy") is { } strategy ? Name(strategies[strategy]) : null,
                Text(suggested, "suggestedFamilyActivity"),
                objective?.Id);
        }
    }

    /// <summary>Items with the same section are together, where the first of them is in the tool.</summary>
    public static IReadOnlyList<ChecklistSection> Sections(IReadOnlyList<ChecklistItem> items) =>
        [.. items.GroupBy(i => i.Section).Select(g => new ChecklistSection(g.Key, [.. g]))];

    private static ChecklistSnapshot? Frozen(ChecklistVersion version) =>
        version.Content is { } content ? JsonSerializer.Deserialize<ChecklistSnapshot>(content, JsonSerializerOptions.Web) : null;

    private static async Task<Dictionary<Guid, ReferenceDefinition>> ByIdAsync(CatalogDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        Guid[] wanted = [.. ids.Distinct()];
        return await db.Definitions.AsNoTracking().Where(d => wanted.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
    }

    private static EntryName Name(ReferenceDefinition d) => new(d.Id, d.Code, d.NameAr, d.NameEn);

    private static Guid? IdOf(JsonObject attributes, string name) => attributes[name]?.GetValue<string>() is { } id ? Guid.Parse(id) : null;

    private static LocalizedText? Text(JsonObject attributes, string name) => attributes[name].Deserialize<LocalizedText>(JsonSerializerOptions.Web);
}
