using System.Net;
using System.Text.Json;
using Integration.Tests.EducationalFoundation;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// The catalog's objectives: under a goal, linked to skill items, with the defaults and suggestions an IEP is filled
/// from, and read by skill item.
/// </summary>
public sealed class ObjectiveCatalogTests(ApiFactory factory) : ObjectiveTestBase(factory)
{
    [Fact]
    public async Task AHeadSupervisor_AddsAndEditsAnObjective_AndNobodyElseDoes()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "ITEM");
        Guid objective = await CreateAsync(layla, Objectives, Objective("OBJ", place.Goal, [item]));

        JsonElement read = await SendAsync(layla, HttpMethod.Put, $"{Objectives}/{objective}",
            Objective("OBJ", place.Goal, [item], performance: "Reads aloud"), HttpStatusCode.OK);
        Assert.Equal("Reads aloud", read.GetProperty("nameEn").GetString());
        Assert.Equal(["COG", "GOAL"], read.GetProperty("ancestors").EnumerateArray().Select(a => a.GetProperty("code").GetString()));
        Assert.Equal(["OBJ"], Codes(await ItemsAsync(layla, $"{Objectives}?search=reads aloud")));
        Assert.Equal(["OBJ"], Codes(await ItemsAsync(layla, $"{Objectives}?ancestorId={place.Domain}")));

        foreach (HttpClient reader in await ReadersAsync())
        {
            await GetAsync(reader, $"{Objectives}/{objective}");
            await SendAsync(reader, HttpMethod.Post, Objectives, Objective("NEW", place.Goal, [item]), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Put, $"{Objectives}/{objective}", Objective("OBJ", place.Goal, [item]), HttpStatusCode.Forbidden);
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, Objectives, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Get, $"{SkillItems}/{item}/objectives", null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Post, Objectives, Objective("NEW", place.Goal, [item]), HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Put, $"{Objectives}/{objective}", Objective("OBJ", place.Goal, [item]), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AnObjective_SitsUnderOneGoal_WithItsThreePartsInArabicAndEnglish()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid[] items = [await RatedItemAsync(layla, place, "ITEM")];

        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", null, items), "parentId");
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Domain, items), "parentId");
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, items, performance: ""), "nameEn");
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, items, new { criterion = Text("8 of 10") }), "attributes.condition");
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, items, new { condition = Text("In class") }), "attributes.criterion");
        await AssertInvalidAsync(layla, Objectives,
            Objective("OBJ", place.Goal, items, new { condition = new { ar = "في الفصل" }, criterion = Text("8 of 10") }), "attributes.condition.en");
        await AssertInvalidAsync(layla, Objectives,
            Objective("OBJ", place.Goal, items, new { condition = Text("In class"), criterion = new { en = "8 of 10" } }), "attributes.criterion.ar");
        Assert.Empty(await ItemsAsync(layla, Objectives));

        // Two objectives of one goal may share the performance and differ in the condition.
        await CreateAsync(layla, Objectives, Objective("CLASS", place.Goal, items, new { condition = Text("In class"), criterion = Text("8 of 10") }));
        await CreateAsync(layla, Objectives, Objective("HOME", place.Goal, items, new { condition = Text("At home"), criterion = Text("8 of 10") }));
    }

    [Fact]
    public async Task AnObjective_NeedsASkillItem_AndHasNoOtherLinkToAdd()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "ITEM");
        Guid category = await CreateAsync(layla, $"{Catalog}/medical-categories", Named("CAT"));
        Guid diagnosis = await CreateAsync(layla, $"{Catalog}/medical-diagnoses", Named("DX", parentId: category));
        Guid specialization = await CreateAsync(layla, $"{Catalog}/specializations", Named("SPEECH"));

        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, []), "links.skillItems");
        await AssertInvalidAsync(layla, Objectives, Named("OBJ", parentId: place.Goal, attributes: Wording()), "links.skillItems");
        foreach (Guid other in new[] { category, diagnosis, specialization })
        {
            await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, [item, other]), "links.skillItems");
        }

        foreach ((string set, Guid target) in new[]
                 {
                     ("medicalDiagnoses", diagnosis), ("diagnoses", diagnosis), ("medicalCategories", category), ("categories", category),
                     ("specializations", specialization), ("requiredSpecializations", specialization),
                 })
        {
            Dictionary<string, Guid[]> links = new() { ["skillItems"] = [item], [set] = [target] };
            await AssertInvalidAsync(layla, Objectives, Named("OBJ", parentId: place.Goal, attributes: Wording(), links: links), $"links.{set}");
        }

        // Its last skill item cannot be taken away. An edit that leaves the links out keeps them.
        Guid objective = await CreateAsync(layla, Objectives, Objective("OBJ", place.Goal, [item]));
        await SendAsync(layla, HttpMethod.Put, $"{Objectives}/{objective}", Objective("OBJ", place.Goal, []), HttpStatusCode.BadRequest);
        JsonElement kept = await SendAsync(layla, HttpMethod.Put, $"{Objectives}/{objective}",
            Named("OBJ", parentId: place.Goal, attributes: Wording()), HttpStatusCode.OK);
        Assert.Equal(["ageRanges", "skillItems"], kept.GetProperty("links").EnumerateObject().Select(l => l.Name).Order(StringComparer.Ordinal));
        Assert.Equal(item, Id(Assert.Single(kept.GetProperty("links").GetProperty("skillItems").EnumerateArray())));
    }

    [Fact]
    public async Task AnObjective_IsRated0To10WithTarget10_UnlessTheMaintainerSetsAnother()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "ITEM");

        await CreateAsync(layla, Objectives, Objective("DEFAULT", place.Goal, [item]));
        await CreateAsync(layla, Objectives, Objective("LOWER", place.Goal, [item], Wording(target: 7)));
        await CreateAsync(layla, Objectives, Objective("PERCENT", place.Goal, [item], Wording("PercentCorrect", 80)));

        Dictionary<string, JsonElement> read = await OfItemAsync(layla, item);
        Assert.Equal(("Rating", 10m), Measured(read["DEFAULT"]));
        Assert.Equal(("Rating", 7m), Measured(read["LOWER"]));
        Assert.Equal(("PercentCorrect", 80m), Measured(read["PERCENT"]));

        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, [item], Wording("YesNo")), "attributes.measurementType");
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, [item], Wording("Rating", 11)), "attributes.target");
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, [item], Wording("Rating", 7.5m)), "attributes.target");
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, [item], Wording("PercentCorrect", 101)), "attributes.target");

        // Nothing gives these a default: a percent has none, and no skill item here is a quantity.
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, [item], Wording("PercentCorrect")), "attributes.target");
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, [item], Wording("Quantity")), "attributes.target");
    }

    [Fact]
    public async Task AnObjectiveForAQuantityItem_TakesTheItemsOwnTarget_UnlessTheMaintainerSetsAnother()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid slow = await QuantityItemAsync(layla, place, "SLOW", 40);
        Guid fast = await QuantityItemAsync(layla, place, "FAST", 62.5m);
        await CreateAsync(layla, Objectives, Objective("OWN", place.Goal, [slow, fast], Wording("Quantity")));
        await CreateAsync(layla, Objectives, Objective("SET", place.Goal, [slow, fast], Wording("Quantity", 50)));

        Assert.Equal(("Quantity", 40m), Measured((await OfItemAsync(layla, slow))["OWN"]));
        Assert.Equal(("Quantity", 62.5m), Measured((await OfItemAsync(layla, fast))["OWN"]));
        Assert.Equal(("Quantity", 50m), Measured((await OfItemAsync(layla, slow))["SET"]));

        // The default is the item's target as it is today.
        await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{slow}", Named("SLOW", parentId: place.SkillArea, attributes: new
        {
            type = "Quantity", discipline = place.Discipline, unit = Text("words"), target = 45, direction = "HigherIsBetter",
        }), HttpStatusCode.OK);
        Assert.Equal(("Quantity", 45m), Measured((await OfItemAsync(layla, slow))["OWN"]));
    }

    [Fact]
    public async Task AnObjective_CarriesNoMasteryRule_UntilTheMaintainerSetsOne()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "ITEM");
        Guid objective = await CreateAsync(layla, Objectives, Objective("OBJ", place.Goal, [item]));
        Assert.Equal(JsonValueKind.Null, (await OfItemAsync(layla, item))["OBJ"].GetProperty("masteryRule").ValueKind);

        foreach (bool consecutive in new[] { true, false })
        {
            await SendAsync(layla, HttpMethod.Put, $"{Objectives}/{objective}",
                Objective("OBJ", place.Goal, [item], Wording(masteryRule: new { sessions = 5, consecutive })), HttpStatusCode.OK);
            JsonElement rule = (await OfItemAsync(layla, item))["OBJ"].GetProperty("masteryRule");
            Assert.Equal(5, rule.GetProperty("sessions").GetInt32());
            Assert.Equal(consecutive, rule.GetProperty("consecutive").GetBoolean());
        }

        foreach (object wrong in new object[]
                 {
                     new { sessions = 0, consecutive = true }, new { sessions = 2.5, consecutive = true }, new { sessions = 3 },
                     new { consecutive = true }, new { sessions = 3, consecutive = true, share = 80 }, "3 in a row",
                 })
        {
            await AssertInvalidAsync(layla, Objectives, Objective("NEW", place.Goal, [item], Wording(masteryRule: wrong)), "attributes.masteryRule");
        }

        await SendAsync(layla, HttpMethod.Put, $"{Objectives}/{objective}", Objective("OBJ", place.Goal, [item]), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, (await OfItemAsync(layla, item))["OBJ"].GetProperty("masteryRule").ValueKind);
    }

    [Fact]
    public async Task AnObjective_CanSuggestATeachingStrategy_AndAFamilyActivity()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "ITEM");
        Guid strategy = await CreateAsync(ahmed, Strategies, Named("MODEL"));
        await CreateAsync(layla, Objectives, Objective("PLAIN", place.Goal, [item]));
        await CreateAsync(layla, Objectives, Objective("HELPED", place.Goal, [item],
            Wording(strategy: strategy, familyActivity: new { ar = "اقرأ معه قصة قصيرة كل مساء" })));

        Dictionary<string, JsonElement> read = await OfItemAsync(layla, item);
        Assert.Equal(strategy, Id(read["HELPED"].GetProperty("suggestedStrategy")));
        Assert.Equal("Entry MODEL", read["HELPED"].GetProperty("suggestedStrategy").GetProperty("nameEn").GetString());
        Assert.Equal("اقرأ معه قصة قصيرة كل مساء", read["HELPED"].GetProperty("suggestedFamilyActivity").GetProperty("ar").GetString());
        Assert.Equal(JsonValueKind.Null, read["PLAIN"].GetProperty("suggestedStrategy").ValueKind);
        Assert.Equal(JsonValueKind.Null, read["PLAIN"].GetProperty("suggestedFamilyActivity").ValueKind);

        // Picked from the list, never typed; and one no longer in use is not suggested.
        await AssertInvalidAsync(layla, Objectives, Objective("OBJ", place.Goal, [item], Wording(strategy: item)), "attributes.suggestedStrategy");
        await SendAsync(ahmed, HttpMethod.Post, $"{Strategies}/{strategy}/deactivate", null, HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, (await OfItemAsync(layla, item))["HELPED"].GetProperty("suggestedStrategy").ValueKind);
    }

    [Fact]
    public async Task ACareTeamMember_AsksForTheObjectivesOfASkillItem_AndGetsEveryActiveOne()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid first = await RatedItemAsync(layla, place, "FIRST");
        Guid second = await RatedItemAsync(layla, place, "SECOND");
        Guid none = await RatedItemAsync(layla, place, "NONE");
        await CreateAsync(layla, Objectives, Objective("BOTH", place.Goal, [first, second]));
        Guid only = await CreateAsync(layla, Objectives, Objective("ONLY", place.Goal, [first]));

        using HttpClient mohamed = await MohamedAsync();
        Dictionary<string, JsonElement> read = await OfItemAsync(mohamed, first);
        Assert.Equal(["BOTH", "ONLY"], read.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["BOTH"], (await OfItemAsync(mohamed, second)).Keys);
        Assert.Empty(await OfItemAsync(mohamed, none));
        await SendAsync(mohamed, HttpMethod.Get, $"{SkillItems}/{only}/objectives", null, HttpStatusCode.NotFound);

        JsonElement objective = read["ONLY"];
        Assert.Equal(only, Id(objective));
        Assert.Equal(place.Goal, Id(objective.GetProperty("goal")));
        Assert.Equal("Entry GOAL", objective.GetProperty("goal").GetProperty("nameEn").GetString());
        Assert.Equal("COG", objective.GetProperty("goal").GetProperty("domain").GetProperty("code").GetString());
        Assert.Equal(("يقرأ", "Reads"), Both(objective.GetProperty("performance")));
        Assert.Equal(("نص", "In class"), Both(objective.GetProperty("condition")));
        Assert.Equal(("نص", "8 of 10"), Both(objective.GetProperty("criterion")));
        Assert.True(objective.GetProperty("isReviewed").GetBoolean());

        await SendAsync(layla, HttpMethod.Post, $"{Objectives}/{only}/deactivate", null, HttpStatusCode.OK);
        Assert.Equal(["BOTH"], (await OfItemAsync(mohamed, first)).Keys);
        await SendAsync(layla, HttpMethod.Post, $"{Goals}/{place.Goal}/deactivate", null, HttpStatusCode.OK);
        Assert.Empty(await OfItemAsync(mohamed, first));
        Assert.Equal(2, (await ItemsAsync(layla, Objectives)).Length);
    }

    [Fact]
    public async Task TheSeed_HasADraftObjectiveForEverySkillItem_UnderAGoal_UsableAndNotReviewed()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();
        JsonElement[] goals = await ItemsAsync(layla, Goals);
        JsonElement[] objectives = await ItemsAsync(layla, $"{Objectives}?search=OBJ-");
        JsonElement[] items = await ItemsAsync(layla, $"{SkillItems}?search=EVS-");
        Assert.Equal(87, items.Length);
        Assert.Equal(87, objectives.Length);
        Assert.All(goals.Concat(objectives), e =>
        {
            Assert.False(e.GetProperty("isReviewed").GetBoolean());
            Assert.True(e.GetProperty("isEffectivelyActive").GetBoolean());
        });

        Guid academic = Id((await ItemsAsync(layla, $"{Domains}?search=ACD")).Single());
        Assert.Contains(goals, g => g.GetProperty("parentId").GetGuid() == academic);
        Assert.All(goals, g => Assert.Equal(g.GetProperty("parentId").GetGuid() == academic, g.GetProperty("attributes").TryGetProperty("subject", out _)));

        using HttpClient mohamed = await MohamedAsync();
        Dictionary<string, decimal> targets = [];
        foreach (JsonElement item in items)
        {
            JsonElement objective = Assert.Single((await OfItemAsync(mohamed, Id(item))).Values);
            JsonElement attributes = item.GetProperty("attributes");
            Assert.Equal(attributes.GetProperty("type").GetString(), objective.GetProperty("measurementType").GetString());
            decimal expected = attributes.TryGetProperty("target", out JsonElement own) ? own.GetDecimal() : 10;
            Assert.Equal(expected, objective.GetProperty("target").GetDecimal());
        }

        // A seeded objective is saved like any other, and seeding again brings nothing back or twice.
        JsonElement seeded = await GetAsync(layla, $"{Objectives}/{Id(objectives[0])}");
        await SendAsync(layla, HttpMethod.Put, $"{Objectives}/{Id(seeded)}", new
        {
            nameAr = "صياغة جديدة", nameEn = "New wording", parentId = seeded.GetProperty("parentId").GetGuid(), attributes = seeded.GetProperty("attributes"),
        }, HttpStatusCode.OK);
        JsonElement goal = goals.First(g => g.GetProperty("parentId").GetGuid() == academic);
        await SendAsync(layla, HttpMethod.Put, $"{Goals}/{Id(goal)}", new
        {
            nameAr = "هدف جديد", nameEn = "New goal", parentId = academic, attributes = goal.GetProperty("attributes"),
        }, HttpStatusCode.OK);
        await StarterSeedTests.SeedStarterAsync(Factory);
        Assert.Equal(87, (await ItemsAsync(layla, $"{Objectives}?search=OBJ-")).Length);
        Assert.Equal(goals.Length, (await ItemsAsync(layla, Goals)).Length);
    }

    [Fact]
    public async Task TheSeed_LeavesTheAcademicGoalsOut_UntilTheirSubjectsExist()
    {
        await StarterSeedTests.SeedStarterAsync(Factory, education: false);
        using HttpClient layla = await LaylaAsync();
        Guid academic = Id((await ItemsAsync(layla, $"{Domains}?search=ACD")).Single());
        Assert.NotEmpty(await ItemsAsync(layla, Goals));
        Assert.Empty(await ItemsAsync(layla, $"{Goals}?parentId={academic}"));

        await StarterSeedTests.SeedStarterAsync(Factory);
        await StarterSeedTests.SeedStarterAsync(Factory);
        Assert.Equal(3, (await ItemsAsync(layla, $"{Goals}?parentId={academic}")).Length);
        Assert.Equal(87, (await ItemsAsync(layla, $"{Objectives}?search=OBJ-")).Length);
    }

    [Fact]
    public async Task TheSeed_MakesNoObjective_ForASkillItemThatWasDeleted()
    {
        // The academic objectives wait for their subjects, and one of their skill items is gone by then.
        await StarterSeedTests.SeedStarterAsync(Factory, education: false);
        using HttpClient layla = await LaylaAsync();
        Guid item = Id((await ItemsAsync(layla, $"{SkillItems}?search=EVS-WPM")).Single());
        await SendAsync(layla, HttpMethod.Delete, $"{SkillItems}/{item}", null, HttpStatusCode.NoContent);

        for (int start = 0; start < 2; start++)
        {
            await StarterSeedTests.SeedStarterAsync(Factory);
            string[] codes = Codes(await ItemsAsync(layla, $"{Objectives}?search=OBJ-"));
            Assert.Equal(86, codes.Length);
            Assert.DoesNotContain("OBJ-WPM", codes);
        }
    }

    /// <summary>The objectives of a skill item, by code.</summary>
    private static async Task<Dictionary<string, JsonElement>> OfItemAsync(HttpClient client, Guid item) =>
        (await GetAsync(client, $"{SkillItems}/{item}/objectives")).EnumerateArray().ToDictionary(o => o.GetProperty("code").GetString()!);

    private static (string?, decimal) Measured(JsonElement objective) =>
        (objective.GetProperty("measurementType").GetString(), objective.GetProperty("target").GetDecimal());

    private static (string?, string?) Both(JsonElement text) => (text.GetProperty("ar").GetString(), text.GetProperty("en").GetString());

    private static object Text(string en) => new { ar = "نص", en };

    /// <summary>The attributes of an objective: its condition and criterion, and what the maintainer sets.</summary>
    private static object Wording(
        string? measurementType = null, decimal? target = null, object? masteryRule = null, Guid? strategy = null, object? familyActivity = null) => new
    {
        condition = Text("In class"), criterion = Text("8 of 10"), measurementType, target, masteryRule,
        suggestedStrategy = strategy, suggestedFamilyActivity = familyActivity,
    };

    private static object Objective(string code, Guid? goal, Guid[] skillItems, object? attributes = null, string performance = "Reads") =>
        new { code, nameAr = "يقرأ", nameEn = performance, parentId = goal, attributes = attributes ?? Wording(), links = new { skillItems } };
}
