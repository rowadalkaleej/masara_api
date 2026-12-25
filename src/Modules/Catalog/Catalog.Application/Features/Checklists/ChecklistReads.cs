using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;
using Catalog.Domain.Checklists;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static Catalog.Application.Features.Entries.EntryReads;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Checklists;

/// <summary>What a version stores of one item: what the skill item itself does not say.</summary>
/// <param name="Objective">The objective made from the item, while the item has a goal.</param>
internal sealed record ChecklistItemRef(LocalizedText Section, Guid SkillItem, Guid? Objective);

/// <param name="Stamp">Another one after any change to the checklist, to the version or to an entry its items are read from.</param>
internal sealed record ChecklistContent(IReadOnlyList<ChecklistItem> Items, uint Stamp);

/// <summary>A whole version, as it is stored once it is frozen.</summary>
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

    /// <param name="checklist">The version of the checklist's own entry.</param>
    public static async Task<ChecklistContent> ReadAsync(CatalogDbContext db, uint checklist, ChecklistVersion version, CancellationToken ct)
    {
        (IReadOnlyList<ChecklistItem> items, IReadOnlyList<ReferenceDefinition> entries) = Frozen(version) is { } frozen
            ? (frozen.Items, [])
            : await ReadItemsAsync(db, ItemsOf(version), ct);
        return new ChecklistContent(items, ChecklistStamp.Of(checklist, version.Version, entries));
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
        Guid discipline = IdOf(attributes, A.Discipline)!.Value;
        return new ChecklistSnapshot(
            checklist.NameAr, checklist.NameEn, checklist.DescriptionAr, checklist.DescriptionEn,
            Name(await db.Definitions.AsNoTracking().FirstAsync(d => d.Id == discipline, ct)),
            attributes[A.MasteryRule].Deserialize<ChecklistMasteryRule>(JsonSerializerOptions.Web)!,
            (await ReadItemsAsync(db, ItemsOf(version), ct)).Items);
    }

    /// <summary>The items as the catalog has them today, and every entry they are read from.</summary>
    public static async Task<(IReadOnlyList<ChecklistItem> Items, IReadOnlyList<ReferenceDefinition> Entries)> ReadItemsAsync(
        CatalogDbContext db, IReadOnlyList<ChecklistItemRef> refs, CancellationToken ct)
    {
        Dictionary<Guid, ReferenceDefinition> skillItems = await ByIdAsync(db, refs.Select(r => r.SkillItem), ct);
        Dictionary<Guid, ReferenceDefinition> areas = await ByIdAsync(db, skillItems.Values.Select(i => i.ParentId!.Value), ct);
        Dictionary<Guid, ReferenceDefinition> objectives = await ByIdAsync(db, refs.Select(r => r.Objective).OfType<Guid>(), ct);
        Dictionary<Guid, ReferenceDefinition> goals = await ByIdAsync(db, objectives.Values.Select(o => o.ParentId!.Value), ct);
        Dictionary<Guid, ReferenceDefinition> strategies = await ByIdAsync(db,
            objectives.Values.Select(o => IdOf(DefinitionAttributes.Parse(o.Attributes), A.SuggestedStrategy)).OfType<Guid>(), ct);
        return ([.. refs.Select(Read)], [.. new[] { skillItems, areas, objectives, goals, strategies }.SelectMany(d => d.Values)]);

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
                measured[A.Type]!.GetValue<string>(),
                Text(measured, A.Unit),
                measured[A.Target]?.GetValue<decimal>(),
                measured[A.Direction]?.GetValue<string>(),
                measured[A.AgeFromMonths]?.GetValue<int>(),
                measured[A.AgeToMonths]?.GetValue<int>(),
                Name(areas[skillItem.ParentId!.Value]),
                goal is null ? null : new LocalizedText(goal.NameAr, goal.NameEn),
                goal?.Id,
                goal is null ? null : IdOf(DefinitionAttributes.Parse(goal.Attributes), A.Subject),
                IdOf(suggested, A.SuggestedStrategy) is { } strategy ? Name(strategies[strategy]) : null,
                Text(suggested, A.SuggestedFamilyActivity),
                objective?.Id);
        }
    }

    /// <summary>Items with the same section are together, where the first of them is on the checklist.</summary>
    public static IReadOnlyList<ChecklistSection> Sections(IReadOnlyList<ChecklistItem> items) =>
        [.. items.GroupBy(i => i.Section).Select(g => new ChecklistSection(g.Key, [.. g]))];

    private static ChecklistSnapshot? Frozen(ChecklistVersion version) =>
        version.Content is { } content ? JsonSerializer.Deserialize<ChecklistSnapshot>(content, JsonSerializerOptions.Web) : null;
}
