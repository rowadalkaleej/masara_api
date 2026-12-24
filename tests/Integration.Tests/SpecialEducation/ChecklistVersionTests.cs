using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Outbox;
using Catalog.Contracts.Checklists;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// The versions of a checklist. No module starts a diagnosis with a checklist yet, so the tests tell the catalog
/// themselves, the way that module will: on the outbox.
/// </summary>
public sealed class ChecklistVersionTests(ApiFactory factory) : ChecklistTestBase(factory)
{
    [Fact]
    public async Task AChecklistMadeByHand_StartsAtVersion1_UsableAtOnce_AndNothingInItWaitsForAReview()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists,
            Checklist(place, Item(place, "Points") with { Goal = Text("Understands") }), HttpStatusCode.Created);
        Assert.Equal(1, created.GetProperty("currentVersion").GetInt32());
        Assert.Equal(["1 current"], await VersionsAsync(layla, Id(created)));

        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal([Id(created)], (await GetAsync(mohamed, $"{Checklists}/lookup")).EnumerateArray().Select(Id));
        foreach (string list in new[] { Checklists, SkillItems, Goals, Objectives })
        {
            Assert.Empty(await ItemsAsync(layla, $"{list}?review=needed"));
            Assert.All(await ItemsAsync(layla, list), e => Assert.True(e.GetProperty("isEffectivelyActive").GetBoolean()));
        }
    }

    [Fact]
    public async Task AnEditOfAChecklistThatNoDiagnosisUsed_ChangesItsVersionInPlace()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place, Item(place, "Points")));

        await SaveAsync(layla, checklist, place, Item(place, "Waves"), Item(place, "Claps"));
        await SendAsync(layla, HttpMethod.Put, $"{Checklists}/{checklist}", Checklist(place, "Renamed"), HttpStatusCode.OK);

        Assert.Equal(["1 current"], await VersionsAsync(layla, checklist));
        JsonElement first = await VersionAsync(layla, checklist, 1);
        Assert.Equal(["Waves", "Claps"], Names(first));
        Assert.Equal("Renamed", first.GetProperty("nameEn").GetString());
    }

    [Fact]
    public async Task AnEditOfAChecklistThatADiagnosisUsed_MakesANewVersion_AndTheEarlierOneStaysAsItWas()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        CheckItem points = Item(place, "Points") with { Goal = Text("Understands"), HomeActivity = Text("Read together"), AgeFromMonths = 12, AgeToMonths = 24 };
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, points, Item(place, "Waves")), HttpStatusCode.Created);
        Guid checklist = Id(created);
        Guid pointsId = Id(ItemsOf(created)[0]);

        await StartDiagnosisAsync(checklist, 1);
        JsonElement started = await VersionAsync(layla, checklist, 1);
        Assert.Equal(["1 current used"], await VersionsAsync(layla, checklist));
        Assert.True((await GetAsync(layla, $"{Checklists}/{checklist}")).GetProperty("currentVersionIsUsed").GetBoolean());

        // Everything about an item changes, one is removed and one is added.
        CheckItem changed = new()
        {
            Id = pointsId, Name = Text("Points far"), Section = Text("Section B"), SkillArea = second, Type = "Rating", Goal = Text("Follows"),
        };
        JsonElement[] now = await SaveAsync(layla, checklist, place, changed, Item(place, "Claps"));
        Assert.Equal(["Points far", "Claps"], now.Select(Name));
        Assert.Equal(["2 current", "1 used"], await VersionsAsync(layla, checklist));
        AssertSame(started, await VersionAsync(layla, checklist, 1));

        // The new version has not been used yet: it is edited in place, until a diagnosis starts with it.
        await SaveAsync(layla, checklist, place, changed);
        Assert.Equal(["2 current", "1 used"], await VersionsAsync(layla, checklist));
        await StartDiagnosisAsync(checklist, 2);
        JsonElement edited = await SendAsync(layla, HttpMethod.Put, $"{Checklists}/{checklist}", Checklist(place, "Renamed"), HttpStatusCode.OK);
        Assert.Equal((3, false), (edited.GetProperty("currentVersion").GetInt32(), edited.GetProperty("currentVersionIsUsed").GetBoolean()));
        Assert.Equal(["3 current", "2 used", "1 used"], await VersionsAsync(layla, checklist));
        Assert.Equal(["Speech checklist", "Speech checklist", "Renamed"], await Task.WhenAll(Enumerable.Range(1, 3)
            .Select(async n => (await VersionAsync(layla, checklist, n)).GetProperty("nameEn").GetString()!)));
        Assert.Equal(["Points far"], Names(await VersionAsync(layla, checklist, 3)));

        // Each version is read by the care team, with its own items, sections and skill areas.
        using HttpClient mohamed = await MohamedAsync();
        JsonElement first = await VersionAsync(mohamed, checklist, 1);
        AssertSame(started, first);
        Assert.Equal(["Points", "Waves"], Names(first));
        JsonElement item = ItemsOf(first)[0];
        Assert.Equal(("AREA", "YesNo", 12, "Understands"), (item.GetProperty("skillArea").GetProperty("code").GetString(), item.GetProperty("type").GetString(),
            item.GetProperty("ageFromMonths").GetInt32(), item.GetProperty("goal").GetProperty("en").GetString()));
        Assert.Equal("Section A", Assert.Single(first.GetProperty("sections").EnumerateArray()).GetProperty("name").GetProperty("en").GetString());
        Assert.Equal((80, 3), (first.GetProperty("masteryRule").GetProperty("percent").GetInt32(), first.GetProperty("masteryRule").GetProperty("sessions").GetInt32()));
        Assert.Equal("DISC", first.GetProperty("discipline").GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnyChangeToAUsedChecklist_MakesOneVersion_AndASaveWithoutAChangeMakesNone()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem[] items = [Item(place, "Points") with { Goal = Text("Understands") }, Item(place, "Waves")];
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, items), HttpStatusCode.Created);
        Guid checklist = Id(created);
        items = [.. items.Zip(ItemsOf(created), (sent, read) => sent with { Id = Id(read) })];
        int version = 1;

        foreach (CheckItem[] edit in new CheckItem[][]
                 {
                     [items[1], items[0]],
                     [items[0] with { Section = Text("Section B") }, items[1]],
                     [items[0] with { HomeActivity = Text("Read") }, items[1]],
                     [items[0] with { AgeFromMonths = 1, AgeToMonths = 2 }, items[1]],
                     [items[0]],
                 })
        {
            await SaveAsync(layla, checklist, place, items);
            version = await StartWithCurrentAsync();
            await SaveAsync(layla, checklist, place, items);
            Assert.Equal(version, await CurrentAsync());

            await SaveAsync(layla, checklist, place, edit);
            Assert.Equal(version + 1, await CurrentAsync());
        }

        version = await StartWithCurrentAsync();
        await SendAsync(layla, HttpMethod.Put, $"{Checklists}/{checklist}",
            Checklist(place, "Speech checklist", masteryRule: new { percent = 90, sessions = 3, consecutive = true }), HttpStatusCode.OK);
        Assert.Equal(version + 1, await CurrentAsync());

        // A state is no edit, and neither is a refused save.
        version = await StartWithCurrentAsync();
        await SendAsync(layla, HttpMethod.Post, $"{Checklists}/{checklist}/deactivate", null, HttpStatusCode.OK);
        await AssertRefusedAsync(layla, checklist, place, "items[0].section", items[0] with { Section = null });
        Assert.Equal(version, await CurrentAsync());

        async Task<int> CurrentAsync() => (await GetAsync(layla, $"{Checklists}/{checklist}")).GetProperty("currentVersion").GetInt32();

        async Task<int> StartWithCurrentAsync()
        {
            int current = await CurrentAsync();
            await StartDiagnosisAsync(checklist, current);
            return current;
        }
    }

    [Fact]
    public async Task AUsedVersion_StaysAsItWas_WhenItsEntriesAreEditedOnTheirOwnPages()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists,
            Checklist(place, Item(place, "Points") with { Goal = Text("Understands") }), HttpStatusCode.Created);
        JsonElement item = Assert.Single(ItemsOf(created));

        // Until a diagnosis starts, the checklist reads the entries as they are today.
        await RenameAsync("Points today");
        Assert.Equal(["Points today"], Names(await VersionAsync(layla, Id(created), 1)));

        await StartDiagnosisAsync(Id(created), 1);
        JsonElement started = await VersionAsync(layla, Id(created), 1);
        await RenameAsync("Points tomorrow");
        await SendAsync(layla, HttpMethod.Put, $"{SkillAreas}/{place.SkillArea}", Named("AREA", "Other name", place.Domain), HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Post, $"{Goals}/{item.GetProperty("goalId").GetGuid()}/deactivate", null, HttpStatusCode.OK);
        await StartDiagnosisAsync(Id(created), 1);
        AssertSame(started, await VersionAsync(layla, Id(created), 1));
        Assert.Equal(["Points today"], Names(await GetAsync(layla, $"{Checklists}/{Id(created)}")));

        Task RenameAsync(string nameEn) => SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{Id(item)}", new
        {
            nameAr = "يشير", nameEn, parentId = place.SkillArea, attributes = new { type = "YesNo", discipline = place.Discipline },
        }, HttpStatusCode.OK);
    }

    [Fact]
    public async Task TheVersions_AreReadByWhoReadsTheCatalog_AndSayWhoMadeThem()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place, Item(place, "Points")));
        string url = $"{Checklists}/{checklist}/versions";

        foreach (HttpClient reader in await ReadersAsync())
        {
            JsonElement version = Assert.Single((await GetAsync(reader, url)).EnumerateArray());
            Assert.Equal((1, "layla"), (version.GetProperty("itemCount").GetInt32(), version.GetProperty("createdByName").GetString()));
            await GetAsync(reader, $"{url}/1");
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, url, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Get, $"{url}/1", null, HttpStatusCode.Forbidden);

        await SendAsync(layla, HttpMethod.Get, $"{url}/2", null, HttpStatusCode.NotFound);
        await SendAsync(layla, HttpMethod.Get, $"{Checklists}/{place.Goal}/versions", null, HttpStatusCode.NotFound);
        await SendAsync(layla, HttpMethod.Get, $"{Checklists}/{place.Goal}/versions/1", null, HttpStatusCode.NotFound);

        // Audited like the entry itself.
        await StartDiagnosisAsync(checklist, 1);
        await SaveAsync(layla, checklist, place, Item(place, "Waves"));
        JsonElement[] rows = await ItemsAsync(layla, $"/api/v1/audit?module=catalog&entity=ChecklistVersion&entityId={checklist},2");
        Assert.Equal(("Create", "layla@masara.test"), (Assert.Single(rows).GetProperty("action").GetString(), rows[0].GetProperty("userEmail").GetString()));
    }

    [Fact]
    public async Task ASaveOverSomeoneElsesEdit_IsRefused_WhateverPartTheyChanged()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, Item(place, "Points")), HttpStatusCode.Created);
        string url = $"{Checklists}/{Id(created)}";
        CheckItem points = Item(place, "Points") with { Id = Id(ItemsOf(created)[0]) };

        // Only the text of an item changes: neither the checklist's own fields nor its list of items.
        string opened = await ETagAsync();
        await SaveAsync(layla, Id(created), place, points with { Name = Text("Points far") });
        Assert.Equal(HttpStatusCode.Conflict, await PutAsync(opened));
        Assert.Equal(["Points far"], Names(await GetAsync(layla, url)));
        Assert.Equal(HttpStatusCode.OK, await PutAsync(await ETagAsync()));

        async Task<string> ETagAsync() => (await layla.GetAsync(TestApi.Url(url))).Headers.ETag!.Tag;

        async Task<HttpStatusCode> PutAsync(string etag)
        {
            using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url(url)) { Content = JsonContent.Create(Checklist(place, "Renamed")) };
            request.Headers.IfMatch.ParseAdd(etag);
            return (await layla.SendAsync(request)).StatusCode;
        }
    }

    [Fact]
    public async Task TheDisciplineOfAChecklist_IsCorrected_UntilADiagnosisUsedIt()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Place motor = place with { Discipline = await CreateAsync(layla, $"{Catalog}/disciplines", Named("MOTOR")) };
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, Item(place, "Points")), HttpStatusCode.Created);
        string url = $"{Checklists}/{Id(created)}";
        Guid item = Id(ItemsOf(created)[0]);

        // Its items go with it: each is a skill item of the checklist's discipline.
        await SendAsync(layla, HttpMethod.Put, url, Checklist(motor, "Speech checklist"), HttpStatusCode.OK);
        Assert.Equal([item], (await ItemsAsync(layla, $"{SkillItems}?discipline={motor.Discipline}")).Select(Id));

        // Not when another checklist has the item too.
        CheckItem shared = Item(motor, "Points") with { Id = item };
        await SendAsync(layla, HttpMethod.Post, Checklists, new
        {
            code = "OTHER", nameAr = "أخرى", nameEn = "Other", attributes = new { discipline = motor.Discipline, masteryRule = EightyInThree }, items = new[] { shared },
        }, HttpStatusCode.Created);
        await SendAsync(layla, HttpMethod.Put, url, Checklist(place, "Speech checklist"), HttpStatusCode.BadRequest);

        await StartDiagnosisAsync(Id(created), 1);
        HttpResponseMessage refused = await layla.PutAsJsonAsync(TestApi.Url(url), Checklist(place, "Speech checklist", []));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("\"attributes.discipline\"", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChecklist_HasNoPlaceForLevelWords()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        const string words = "severe delay";
        await AssertInvalidAsync(layla, Checklists, Named("NEW",
            attributes: new { discipline = place.Discipline, masteryRule = EightyInThree, levels = new[] { words } }), "attributes.levels");

        // Sent with an item or beside the items, they are not kept.
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, new
        {
            code = "CHECK", nameAr = "قائمة", nameEn = "Checklist", attributes = new { discipline = place.Discipline, masteryRule = EightyInThree }, levels = new[] { words },
            items = new[] { new { section = Text("Section A"), name = Text("Points"), type = "YesNo", skillArea = place.SkillArea, level = words } },
        }, HttpStatusCode.Created);
        await StartDiagnosisAsync(Id(created), 1);
        foreach (JsonElement read in new[] { created, await GetAsync(layla, $"{Checklists}/{Id(created)}"), await VersionAsync(layla, Id(created), 1) })
        {
            Assert.DoesNotContain(words, read.GetRawText(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("level", read.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private async Task StartDiagnosisAsync(Guid checklist, int version)
    {
        using (IServiceScope scope = Factory.Services.CreateScope())
        {
            SharedDbContext db = scope.ServiceProvider.GetRequiredService<SharedDbContext>();
            db.Outbox().Enqueue(new DiagnosisStartedWithChecklist(Guid.CreateVersion7(), DateTimeOffset.UtcNow, checklist, version));
            await db.SaveChangesAsync();
        }

        await Factory.ProcessOutboxAsync();
    }

    /// <summary>The list of versions, as "2 current used".</summary>
    private static async Task<string[]> VersionsAsync(HttpClient client, Guid checklist) =>
    [
        .. (await GetAsync(client, $"{Checklists}/{checklist}/versions")).EnumerateArray().Select(v =>
            $"{v.GetProperty("number").GetInt32()}{(v.GetProperty("isCurrent").GetBoolean() ? " current" : "")}{(v.GetProperty("isUsed").GetBoolean() ? " used" : "")}"),
    ];

    private static Task<JsonElement> VersionAsync(HttpClient client, Guid checklist, int number) =>
        GetAsync(client, $"{Checklists}/{checklist}/versions/{number}");

    private static void AssertSame(JsonElement before, JsonElement after)
    {
        foreach (string part in new[] { "nameAr", "nameEn", "discipline", "masteryRule", "sections" })
        {
            Assert.True(JsonElement.DeepEquals(before.GetProperty(part), after.GetProperty(part)), $"{part}: {before.GetProperty(part)} is now {after.GetProperty(part)}");
        }
    }
}
