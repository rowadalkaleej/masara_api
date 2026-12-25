using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// Checklists built by hand: a named set of skill items of one discipline, each filled in under a section and counted under
/// a skill area.
/// </summary>
public sealed class ChecklistTests(ApiFactory factory) : ChecklistTestBase(factory)
{
    [Fact]
    public async Task AHeadSupervisor_BuildsAndEditsAChecklist_AndNobodyElseDoes()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place, Item(place, "Points")));
        string url = $"{Checklists}/{checklist}";

        JsonElement edited = await SendAsync(layla, HttpMethod.Put, url, Checklist(place, "Renamed"), HttpStatusCode.OK);
        Assert.Equal("Renamed", edited.GetProperty("nameEn").GetString());

        // Items left out of an edit stay as they are, like a link set.
        Assert.Equal(["Points"], Names(edited));

        foreach (HttpClient reader in (HttpClient[])[.. await ReadersAsync(), await AdminAsync()])
        {
            Assert.Equal(["Points"], Names(await GetAsync(reader, url)));
            Assert.Equal([checklist], (await ItemsAsync(reader, $"{Checklists}?discipline={place.Discipline}")).Select(Id));
            await SendAsync(reader, HttpMethod.Post, Checklists, Checklist(place, "New"), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Put, url, Checklist(place, "Changed"), HttpStatusCode.Forbidden);
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, Checklists, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Get, url, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Post, Checklists, Checklist(place, "New"), HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Put, url, Checklist(place, "Changed"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AChecklist_HasAName_OneDiscipline_AndAMasteryRule()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid motor = await CreateAsync(layla, $"{Catalog}/disciplines", Named("MOTOR"));
        Guid discipline = place.Discipline;
        Guid speech = await CreateAsync(layla, Checklists, Named("SPEECH", attributes: new { discipline, masteryRule = EightyInThree }));
        await CreateAsync(layla, Checklists, Named("MOTOR", attributes: new { discipline = motor, masteryRule = EightyInThree }));

        JsonElement read = await GetAsync(layla, $"{Checklists}/{speech}");
        Assert.Equal("DISC", Assert.Single(read.GetProperty("references").GetProperty("discipline").EnumerateArray()).GetProperty("code").GetString());
        JsonElement rule = read.GetProperty("attributes").GetProperty("masteryRule");
        Assert.Equal((80, 3, true), (rule.GetProperty("percent").GetInt32(), rule.GetProperty("sessions").GetInt32(), rule.GetProperty("consecutive").GetBoolean()));

        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal(["SPEECH"], Codes(await ItemsAsync(mohamed, $"{Checklists}?discipline={discipline}")));
        Assert.Equal(["MOTOR"], Codes(await ItemsAsync(mohamed, $"{Checklists}?search=motor")));

        await AssertInvalidAsync(layla, Checklists, Named("NEW", attributes: new { masteryRule = EightyInThree }), "attributes.discipline");
        await AssertInvalidAsync(layla, Checklists, Named("NEW", attributes: new { discipline = new[] { discipline, motor }, masteryRule = EightyInThree }), "attributes.discipline");
        await AssertInvalidAsync(layla, Checklists, Named("NEW", attributes: new { discipline = place.Domain, masteryRule = EightyInThree }), "attributes.discipline");
        await AssertInvalidAsync(layla, Checklists, new { code = "NEW", nameEn = "New", attributes = new { discipline, masteryRule = EightyInThree } }, "nameAr");
        await AssertInvalidAsync(layla, Checklists, Named("NEW", attributes: new { discipline }), "attributes.masteryRule");
        foreach (object wrong in new object[]
                 {
                     new { sessions = 3, consecutive = true }, new { percent = 0, sessions = 3, consecutive = true }, new { percent = 101, sessions = 3, consecutive = true },
                     new { percent = 80, sessions = 0, consecutive = true }, new { percent = 80, sessions = 3 }, "80% in 3 sessions",
                 })
        {
            await AssertInvalidAsync(layla, Checklists, Named("NEW", attributes: new { discipline, masteryRule = wrong }), "attributes.masteryRule");
        }
    }

    [Fact]
    public async Task TheItemsOfAChecklist_AreAdded_Edited_AndRemoved()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place));
        Assert.Empty(Names(await GetAsync(layla, $"{Checklists}/{checklist}")));

        JsonElement[] added = await SaveAsync(layla, checklist, place, Item(place, "Points"), Item(place, "Waves"));
        Assert.Equal(["Points", "Waves"], added.Select(Name));

        // An item sent with its id is the same item, whatever changed in it.
        CheckItem points = Item(place, "Points to a picture") with { Id = Id(added[0]), SkillArea = second, Section = Text("Section B"), AgeFromMonths = 12, AgeToMonths = 24 };
        JsonElement[] edited = await SaveAsync(layla, checklist, place, points, Item(place, "Waves") with { Id = Id(added[1]) }, Item(place, "Claps"));
        Assert.Equal(["Points to a picture", "Waves", "Claps"], edited.Select(Name));
        Assert.Equal(added.Select(Id), edited.Take(2).Select(Id));
        Assert.Equal("AREA-2", edited[0].GetProperty("skillArea").GetProperty("code").GetString());
        Assert.Equal("Section B", edited[0].GetProperty("section").GetProperty("en").GetString());
        Assert.Equal((12, 24), (edited[0].GetProperty("ageFromMonths").GetInt32(), edited[0].GetProperty("ageToMonths").GetInt32()));

        JsonElement[] left = await SaveAsync(layla, checklist, place, Item(place, "Claps") with { Id = Id(edited[2]) });
        Assert.Equal(["Claps"], left.Select(Name));

        // A removed item stays a skill item of the catalog, and is put back by its id.
        await GetAsync(layla, $"{SkillItems}/{Id(added[1])}");
        await AssertRefusedAsync(layla, checklist, place, "items[0].name", Item(place, "Waves"));
        JsonElement[] back = await SaveAsync(layla, checklist, place, Item(place, "Waves") with { Id = Id(added[1]) });
        Assert.Equal([Id(added[1])], back.Select(Id));
    }

    [Fact]
    public async Task AnItem_NeedsItsSection_AndItsSkillArea_AndMayHaveAgesInMonths()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem good = Item(place, "Points");

        foreach ((CheckItem wrong, string field) in new (CheckItem, string)[]
                 {
                     (good with { Section = null }, ".section"),
                     (good with { Section = new { ar = " ", en = "Section" } }, ".section"),
                     (good with { SkillArea = null }, ".skillArea"),
                     (good with { SkillArea = place.Domain }, ".skillArea"),
                     (good with { Name = null }, ".name.ar"),
                     (good with { Name = new { ar = "يشير" } }, ".name.en"),
                     (good with { Type = null }, ".type"),
                     (good with { Type = "Level" }, ".type"),
                     (good with { AgeFromMonths = 12 }, ".ageToMonths"),
                     (good with { AgeFromMonths = 24, AgeToMonths = 12 }, ".ageToMonths"),
                     (good with { AgeFromMonths = -1, AgeToMonths = 12 }, ".ageFromMonths"),
                     (good with { Type = "Quantity" }, ".unit"),
                 })
        {
            await AssertInvalidAsync(layla, Checklists, Checklist(place, Item(place, "Waves"), wrong), $"items[1]{field}");
        }

        // Every item is checked, and a refused checklist leaves nothing behind.
        HttpResponseMessage both = await PostRawAsync(layla, Checklists, Checklist(place, good with { Section = null }, Item(place, "Waves"), good with { SkillArea = null }));
        string text = await both.Content.ReadAsStringAsync();
        Assert.Contains("\"items[0].section\"", text, StringComparison.Ordinal);
        Assert.Contains("\"items[2].skillArea\"", text, StringComparison.Ordinal);
        Assert.Empty(await ItemsAsync(layla, Checklists));
        Assert.Empty(await ItemsAsync(layla, SkillItems));

        JsonElement read = await SendAsync(layla, HttpMethod.Post, Checklists,
            Checklist(place, good, Item(place, "Waves") with { AgeFromMonths = 0, AgeToMonths = 36 }), HttpStatusCode.Created);
        Assert.Equal([null, 36], ItemsOf(read).Select(i => i.GetProperty("ageToMonths").Deserialize<int?>()));
    }

    [Fact]
    public async Task EveryItem_IsAnOrdinarySkillItem_OfTheChecklistsDiscipline_OfAnyOfTheThreeTypes()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem words = Item(place, "Words") with { Type = "Quantity", Unit = Text("words"), Target = 50, Direction = "HigherIsBetter" };
        JsonElement checklist = await SendAsync(layla, HttpMethod.Post, Checklists,
            Checklist(place, Item(place, "Points"), Item(place, "Shares") with { Type = "Rating" }, words with { AgeFromMonths = 18, AgeToMonths = 24 }), HttpStatusCode.Created);
        JsonElement[] items = ItemsOf(checklist);
        Assert.Equal(["YesNo", "Rating", "Quantity"], items.Select(i => i.GetProperty("type").GetString()));
        Assert.Equal((50m, "HigherIsBetter", "words"), (items[2].GetProperty("target").GetDecimal(), items[2].GetProperty("direction").GetString(),
            items[2].GetProperty("unit").GetProperty("en").GetString()));

        // Read like any other skill item, and in the list of its discipline.
        using HttpClient mohamed = await MohamedAsync();
        JsonElement quantity = await GetAsync(mohamed, $"{SkillItems}/{Id(items[2])}");
        Assert.Equal("Words", quantity.GetProperty("nameEn").GetString());
        Assert.Equal(place.SkillArea, quantity.GetProperty("parentId").GetGuid());
        Assert.Equal(18, quantity.GetProperty("attributes").GetProperty("ageFromMonths").GetInt32());
        Assert.Equal(items.Select(Id).Order(), (await ItemsAsync(mohamed, $"{SkillItems}?discipline={place.Discipline}")).Select(Id).Order());

        // Linked like any other: to an objective made by hand, and in the standard set.
        await CreateAsync(layla, Objectives, Named("BY-HAND", parentId: place.Goal,
            attributes: new { condition = Text("In class"), criterion = Text("8 of 10") }, links: new { skillItems = new[] { Id(items[0]) } }));
        Assert.Single((await GetAsync(mohamed, $"{SkillItems}/{Id(items[0])}/objectives")).EnumerateArray());
        await SendAsync(layla, HttpMethod.Put, $"{Catalog}/standard-set/{Id(items[0])}", null, HttpStatusCode.NoContent);

        // It says which checklists hold it, and stays in their discipline.
        Assert.Contains((await GetAsync(mohamed, $"{SkillItems}/{Id(items[0])}/usage")).EnumerateArray(),
            u => u.GetProperty("kind").GetString() == "catalog.checklist.items" && u.GetProperty("count").GetInt32() == 1);
        Guid motor = await CreateAsync(layla, $"{Catalog}/disciplines", Named("MOTOR"));
        await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{Id(items[0])}",
            Named("ANY", parentId: place.SkillArea, attributes: new { type = "YesNo", discipline = motor }) , HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ReadingAChecklist_GroupsTheItemsBySection_InTheOrderOfTheTool()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place,
            Item(place, "Zips") with { Section = Text("Zero"), SkillArea = second },
            Item(place, "Answers") with { Section = Text("Alpha"), AgeFromMonths = 6, AgeToMonths = 12 },
            Item(place, "Babbles") with { Section = Text("Zero") }));

        using HttpClient mohamed = await MohamedAsync();
        JsonElement[] sections = [.. (await GetAsync(mohamed, $"{Checklists}/{checklist}")).GetProperty("sections").EnumerateArray()];
        Assert.Equal(["Zero: Zips AREA-2 -, Babbles AREA -", "Alpha: Answers AREA 6-12"], sections.Select(s =>
            $"{s.GetProperty("name").GetProperty("en").GetString()}: {string.Join(", ", s.GetProperty("items").EnumerateArray().Select(Line))}"));

        static string Line(JsonElement i) =>
            $"{Name(i)} {i.GetProperty("skillArea").GetProperty("code").GetString()} {i.GetProperty("ageFromMonths")}-{i.GetProperty("ageToMonths")}";
    }

    [Fact]
    public async Task AToolCannotBePutOnAChecklist_NorAnythingButASkillItemOfItsDiscipline()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid motor = await CreateAsync(layla, $"{Catalog}/disciplines", Named("MOTOR"));
        Guid tool = await CreateAsync(layla, $"{Catalog}/tools", Named("TOOL", attributes: new { discipline = place.Discipline }));
        Guid ofMotor = await RatedItemAsync(layla, place with { Discipline = motor }, "MOVES");
        Guid inactive = await RatedItemAsync(layla, place, "OLD");
        await SendAsync(layla, HttpMethod.Post, $"{SkillItems}/{inactive}/deactivate", null, HttpStatusCode.OK);
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place));

        foreach (Guid id in new[] { tool, ofMotor, inactive, place.Goal, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(layla, checklist, place, "items[0].id", Item(place, "Points") with { Id = id });
        }

        // A skill item of the discipline that the catalog has already is put on it, and is there once.
        Guid existing = await RatedItemAsync(layla, place, "KNOWN");
        CheckItem known = Item(place, "Entry KNOWN") with { Id = existing, Name = new { ar = "مدخل KNOWN", en = "Entry KNOWN" }, Type = "Rating" };
        Assert.Equal([existing], (await SaveAsync(layla, checklist, place, known)).Select(Id));
        await AssertRefusedAsync(layla, checklist, place, "items[1].id", known, known);
    }
}
