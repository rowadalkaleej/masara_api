using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>Loading a file onto a checklist the catalog has: always a new version, over earlier ones that stay as they were.</summary>
public sealed class ChecklistLoadVersionTests(ApiFactory factory) : ChecklistLoadTestBase(factory)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadingAChecklistAgain_MakesANewVersion_AndTheEarlierOneStaysAsItWas(bool used)
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        JsonElement created = await ConfirmAsync(layla, Fields(place), FileOf(new FileRow("Points"), new FileRow("Waves"), new FileRow("Claps")));
        Guid checklist = Id(created);
        if (used)
        {
            await StartDiagnosisAsync(checklist, 1);
        }

        JsonElement first = await VersionAsync(layla, checklist, 1);
        byte[] file = FileOf(
            new FileRow("Claps"),
            new FileRow("Points") { SectionAr = "القسم ب", SectionEn = "Section B", Ages = "24-35", GoalAr = "يتابع", GoalEn = "Follows", HomeAr = "العب معه", HomeEn = "Play" },
            new FileRow("Nods"));

        // The preview knows the checklist's own items, and changes none of its versions.
        JsonElement preview = await UploadAsync(layla, $"{Checklists}/{checklist}/load/preview", Fields(place, "Second edition"), file, HttpStatusCode.OK);
        Assert.Empty(Lines(preview));
        Assert.Equal([used ? "1 current used" : "1 current"], await VersionsAsync(layla, checklist));
        AssertSame(first, await VersionAsync(layla, checklist, 1));

        JsonElement loaded = await ReloadAsync(layla, checklist, Fields(place, "Second edition"), file);
        Assert.Equal((checklist, 2, "Second edition"), (Id(loaded), loaded.GetProperty("currentVersion").GetInt32(), loaded.GetProperty("nameEn").GetString()));
        Assert.Equal(["2 current", used ? "1 used" : "1"], await VersionsAsync(layla, checklist));
        AssertSame(first, await VersionAsync(layla, checklist, 1));
        Assert.Equal(["Claps", "Nods", "Points"], Names(await VersionAsync(layla, checklist, 2)));

        // A row the checklist had is the same skill item with the same objective, not a second one.
        Dictionary<string, JsonElement> before = ItemsOf(first).ToDictionary(Name);
        Dictionary<string, JsonElement> now = ItemsOf(loaded).ToDictionary(Name);
        Assert.All(["Points", "Claps"], n => Assert.Equal((Id(before[n]), before[n].GetProperty("objectiveId").GetGuid()), (Id(now[n]), now[n].GetProperty("objectiveId").GetGuid())));
        Assert.Equal((24, "Follows", "Play"), (now["Points"].GetProperty("ageFromMonths").GetInt32(),
            now["Points"].GetProperty("goal").GetProperty("en").GetString(), now["Points"].GetProperty("homeActivity").GetProperty("en").GetString()));
        Assert.Equal((int[])[1, 4, 3, 4], await CountsAsync(layla));

        // The new version is edited by hand in place, and the earlier one still stays.
        CheckItem claps = Item(place, "Claps") with { Id = Id(now["Claps"]), Name = Text("Claps twice"), Goal = Text("Claps") };
        await SaveAsync(layla, checklist, place, claps);
        Assert.Equal(["2 current", used ? "1 used" : "1"], await VersionsAsync(layla, checklist));
        AssertSame(first, await VersionAsync(layla, checklist, 1));
    }

    [Fact]
    public async Task WhatALoadChanges_WaitsForAReviewAgain_AndWhatItLeavesAloneKeepsItsMark()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        FileRow points = new("Points");
        FileRow waves = new("Waves");
        Guid checklist = Id(await ConfirmAsync(layla, Fields(place), FileOf(points, waves)));
        foreach (string list in new[] { Checklists, SkillItems, Goals, Objectives })
        {
            foreach (JsonElement entry in await ItemsAsync(layla, $"{list}?review=needed"))
            {
                await SendAsync(layla, HttpMethod.Post, $"{list}/{Id(entry)}/review", null, HttpStatusCode.OK);
            }
        }

        int[] before = await CountsAsync(layla);
        await ReloadAsync(layla, checklist, Fields(place), FileOf(points, waves with { Ages = "24-35", HomeAr = "العب معه", HomeEn = "Play" }));

        Assert.Equal(["Speech checklist"], await WaitingAsync(Checklists));
        Assert.Equal(["Waves"], await WaitingAsync(SkillItems));
        Assert.Equal(["Waves"], await WaitingAsync(Objectives));
        Assert.Empty(await WaitingAsync(Goals));

        // The same file again is a new version of the same entries.
        await ReloadAsync(layla, checklist, Fields(place), FileOf(points, waves));
        await ReloadAsync(layla, checklist, Fields(place), FileOf(points, waves));
        Assert.Equal(["4 current", "3", "2", "1"], await VersionsAsync(layla, checklist));
        Assert.Equal(before, await CountsAsync(layla));

        async Task<string[]> WaitingAsync(string list) => [.. (await ItemsAsync(layla, $"{list}?review=needed")).Select(e => e.GetProperty("nameEn").GetString()!)];
    }

    [Fact]
    public async Task ARowIsTheItemTheChecklistHadBefore_ThoughItMovedOrWasGoneForAVersion()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        FileRow points = new("Points");
        FileRow waves = new("Waves");
        JsonElement[] first = ItemsOf(await ConfirmAsync(layla, Fields(place), FileOf(points, waves)));
        Guid checklist = (await ItemsAsync(layla, Checklists)).Select(Id).Single();

        // Its English is corrected, then it goes to another skill area, and it comes back after a version without it.
        JsonElement corrected = ItemsOf(await ReloadAsync(layla, checklist, Fields(place), FileOf(points with { ItemEn = "Points to it" }, waves)))[0];
        Assert.Equal((Id(first[0]), "Points to it"), (Id(corrected), Name(corrected)));
        JsonElement moved = ItemsOf(await ReloadAsync(layla, checklist, Fields(place), FileOf(points with { SkillArea = "AREA-2" }, waves)))[0];
        Assert.Equal((Id(first[0]), second), (Id(moved), Id(moved.GetProperty("skillArea"))));
        await ReloadAsync(layla, checklist, Fields(place), FileOf(points));
        Assert.Equal([Id(first[0]), Id(first[1])], ItemsOf(await ReloadAsync(layla, checklist, Fields(place), FileOf(points, waves))).Select(Id));

        // The file does not say how an item is measured, so what was set by hand stays.
        await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{Id(first[0])}", new
        {
            nameAr = "بند Points", nameEn = "Points", parentId = place.SkillArea, attributes = new { type = "Rating", discipline = place.Discipline },
        }, HttpStatusCode.OK);
        Assert.Equal(["Rating", "YesNo"], ItemsOf(await ReloadAsync(layla, checklist, Fields(place), FileOf(points, waves))).Select(i => i.GetProperty("type").GetString()));

        // An item that was taken out of use is not brought back by a file.
        await SendAsync(layla, HttpMethod.Post, $"{SkillItems}/{Id(first[1])}/deactivate", null, HttpStatusCode.OK);
        JsonElement preview = await UploadAsync(layla, $"{Checklists}/{checklist}/load/preview", Fields(place), FileOf(points, waves), HttpStatusCode.OK);
        Assert.Equal(["3 itemAr validation.reference_inactive"], Lines(preview));
    }

    [Fact]
    public async Task ARefusedLoad_LeavesTheChecklistAsItWas()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        FileRow points = new("Points");
        Guid checklist = Id(await ConfirmAsync(layla, Fields(place), FileOf(points)));
        string url = $"{Checklists}/{checklist}/load";
        string opened = (await layla.GetAsync(TestApi.Url($"{Checklists}/{checklist}"))).Headers.ETag!.Tag;

        JsonElement refused = await UploadAsync(layla, url, Fields(place, "Renamed"), FileOf(points with { Ages = "24-35" }, new FileRow("Waves") { SkillArea = "x" }), HttpStatusCode.BadRequest);
        Assert.Equal(["3 skillArea catalog.checklist_file.skill_area_unknown"], Lines(refused.GetProperty("preview")));
        await UploadAsync(layla, $"{Checklists}/{place.Goal}/load", Fields(place), FileOf(points), HttpStatusCode.NotFound);
        await UploadAsync(layla, $"{Checklists}/{place.Goal}/load/preview", Fields(place), FileOf(points), HttpStatusCode.NotFound);
        Assert.Equal(["1 current"], await VersionsAsync(layla, checklist));

        // Version 1 is still the open one: a hand edit changes it in place.
        await SaveAsync(layla, checklist, place, Item(place, "Points") with { Id = Id(ItemsOf(await VersionAsync(layla, checklist, 1))[0]), Name = Text("Points far") });
        Assert.Equal(["Points far"], Names(await VersionAsync(layla, checklist, 1)));

        // A load over someone else's edit is refused like a save.
        Assert.Equal(HttpStatusCode.Conflict, (await UploadAsync(layla, url, Fields(place), FileOf(points), opened)).StatusCode);
        string now = (await layla.GetAsync(TestApi.Url($"{Checklists}/{checklist}"))).Headers.ETag!.Tag;
        HttpResponseMessage loaded = await UploadAsync(layla, url, Fields(place), FileOf(points), now);
        Assert.Equal(HttpStatusCode.OK, loaded.StatusCode);
        Assert.NotEqual(now, loaded.Headers.ETag!.Tag);
    }

    private static Task<JsonElement> ReloadAsync(HttpClient client, Guid checklist, object fields, byte[] file) =>
        UploadAsync(client, $"{Checklists}/{checklist}/load", fields, file, HttpStatusCode.OK);
}
