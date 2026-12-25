using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>The history of a checklist, read from the shared audit endpoint by the checklist's id: its own changes and the
/// changes to its items, which are kept on its versions.</summary>
public sealed class ChecklistHistoryTests(ApiFactory factory) : ChecklistLoadTestBase(factory)
{
    private const string Audit = "/api/v1/audit?module=catalog";

    [Fact]
    public async Task TheItemsAddedRemovedAndReordered_ByHandAndByALoad_AreInTheHistoryOfTheChecklist()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place, Item(place, "Points"), Item(place, "Waves")));
        CheckItem[] items = Known(place, ItemsOf(await GetAsync(layla, $"{Checklists}/{checklist}")));

        items = Known(place, await SaveAsync(layla, checklist, place, [.. items, Item(place, "Claps")]));
        (CheckItem points, CheckItem waves, CheckItem claps) = (items[0], items[1], items[2]);
        await SaveAsync(layla, checklist, place, points, claps);
        await SaveAsync(layla, checklist, place, claps, points);
        JsonElement loaded = await UploadAsync(layla, $"{Checklists}/{checklist}/load", Fields(place), FileOf(new FileRow("Nods")), System.Net.HttpStatusCode.OK);
        Guid nods = Id(Assert.Single(ItemsOf(loaded)));

        JsonElement[] rows = await ItemsAsync(layla, $"{Audit}&entityId={checklist}");
        (string, Guid[])[] expected =
        [
            ($"Create {checklist},2", [nods]),
            ($"Update {checklist},1", [claps.Id!.Value, points.Id!.Value]),
            ($"Update {checklist},1", [points.Id.Value, claps.Id.Value]),
            ($"Update {checklist},1", [points.Id.Value, waves.Id!.Value, claps.Id.Value]),
            ($"Create {checklist},1", [points.Id.Value, waves.Id.Value]),
        ];
        JsonElement[] ofItems = [.. rows.Where(r => Entity(r) == "ChecklistVersion")];
        Assert.Equal(expected.Select(e => e.Item1), ofItems.Select(r => $"{r.GetProperty("action").GetString()} {EntityId(r)}"));
        Assert.Equal(expected.Select(e => e.Item2), ofItems.Select(SkillItemsOf));
        Assert.All(ofItems, r => Assert.Equal("layla@masara.test", r.GetProperty("userEmail").GetString()));

        // Its own changes are still there, and the entity still narrows the list to one of the two.
        Assert.Contains(rows, r => Entity(r) == "ReferenceDefinition" && EntityId(r) == checklist.ToString() && r.GetProperty("action").GetString() == "Create");
        Assert.All(await ItemsAsync(layla, $"{Audit}&entity=ReferenceDefinition&entityId={checklist}"), r => Assert.Equal(checklist.ToString(), EntityId(r)));
    }

    [Fact]
    public async Task TheHistoryOfOneId_IsNeverThatOfAnother_WhateverIsSentAsTheId()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        string checklist = (await CreateAsync(layla, Checklists, Checklist(place, Item(place, "Points")))).ToString();

        // One version by its own id, and not the ones whose number starts the same.
        Assert.Equal($"{checklist},1", EntityId(Assert.Single(await ItemsAsync(layla, $"{Audit}&entityId={checklist},1"))));

        // The wildcards of a pattern are ordinary characters, and the start of an id is not the id.
        foreach (string id in new[] { "%", "_", "\\", $"{checklist[..^1]}_", $"{checklist[..8]}%", $"%{checklist[^12..]}", $"{checklist}\\", checklist[..^1] })
        {
            Assert.Empty(await ItemsAsync(layla, $"{Audit}&entityId={Uri.EscapeDataString(id)}"));
        }
    }

    private static CheckItem[] Known(Place place, JsonElement[] items) => [.. items.Select(i => Item(place, Name(i)) with { Id = Id(i) })];

    private static string? Entity(JsonElement row) => row.GetProperty("entityName").GetString();

    private static string? EntityId(JsonElement row) => row.GetProperty("entityId").GetString();

    /// <summary>The items after the change, in their order.</summary>
    private static Guid[] SkillItemsOf(JsonElement row)
    {
        string items = row.GetProperty("newValues").GetProperty("Items").GetString()!;
        return [.. JsonElement.Parse(items).EnumerateArray().Select(i => i.GetProperty("skillItem").GetGuid())];
    }
}
