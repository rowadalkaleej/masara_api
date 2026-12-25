using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Integration.Tests.SpecialEducation;

/// <summary>What a confirmed checklist file leaves in the catalog, and that a refused one leaves nothing.</summary>
public sealed class ChecklistLoadTests(ApiFactory factory) : ChecklistLoadTestBase(factory)
{
    [Fact]
    public async Task AConfirmedFile_BecomesAChecklist_WithASkillItemForEachRow_UsableAtOnce_AndNotReviewed()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        byte[] file = FileOf(
            new FileRow("Points"),
            new FileRow("Waves") { SectionAr = "القسم ب", SectionEn = "Section B", Ages = "18-23", GoalAr = "يقلد", GoalEn = "Copies" },
            new FileRow("Claps") { ItemEn = null, Ages = null });
        Assert.True((await PreviewAsync(layla, Fields(place), file)).GetProperty("canConfirm").GetBoolean());

        HttpResponseMessage response = await UploadAsync(layla, Load, Fields(place), file);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        var created = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal($"/api/v1/catalog/checklists/{Id(created)}", response.Headers.Location!.OriginalString);

        Assert.Equal(("CHECK", "Speech checklist", 1), (created.GetProperty("code").GetString(), created.GetProperty("nameEn").GetString(), created.GetProperty("currentVersion").GetInt32()));
        Assert.Equal(["1 current"], await VersionsAsync(layla, Id(created)));
        Assert.Equal(["Section A: Points, بند Claps", "Section B: Waves"], created.GetProperty("sections").EnumerateArray().Select(s =>
            $"{s.GetProperty("name").GetProperty("en").GetString()}: {string.Join(", ", s.GetProperty("items").EnumerateArray().Select(Name))}"));
        JsonElement waves = ItemsOf(created).Single(i => Name(i) == "Waves");
        Assert.Equal((18, 23, "YesNo", place.SkillArea), (waves.GetProperty("ageFromMonths").GetInt32(), waves.GetProperty("ageToMonths").GetInt32(),
            waves.GetProperty("type").GetString(), Id(waves.GetProperty("skillArea"))));

        // Each row is an ordinary skill item of the skill area and the discipline.
        JsonElement[] skillItems = await ItemsAsync(layla, $"{SkillItems}?discipline={place.Discipline}&parentId={place.SkillArea}");
        Assert.Equal(["Points", "Waves", "بند Claps"], skillItems.Select(i => i.GetProperty("nameEn").GetString()).Order(StringComparer.Ordinal));

        // The care team works with all of it before anyone reviews it.
        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal([Id(created)], (await GetAsync(mohamed, $"{Checklists}/lookup")).EnumerateArray().Select(Id));
        Assert.Equal(waves.GetProperty("objectiveId").GetGuid(), Id(await OnlyObjectiveAsync(mohamed, waves)));
        foreach ((string list, int loaded) in new[] { (Checklists, 1), (SkillItems, 3), (Goals, 2), (Objectives, 3) })
        {
            JsonElement[] waiting = await ItemsAsync(layla, $"{list}?review=needed");
            Assert.Equal(loaded, waiting.Length);
            Assert.All(waiting, e => Assert.True(e.GetProperty("isEffectivelyActive").GetBoolean()));
        }

        // Only what was loaded waits, and a review is given like any other.
        Assert.Equal([place.Goal], (await ItemsAsync(layla, $"{Goals}?review=done")).Select(Id));
        await SendAsync(layla, HttpMethod.Post, $"{Checklists}/{Id(created)}/review", null, HttpStatusCode.OK);
        Assert.Empty(await ItemsAsync(layla, $"{Checklists}?review=needed"));
    }

    [Fact]
    public async Task TheRows_BecomeAGoalForEachGoalText_AndAnObjectiveForEachItem_WithWhatIsSuggested()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        Guid strategy = await CreateAsync(ahmed, Strategies, Named("MODEL"));
        JsonElement strategies = await GetAsync(layla, Strategies);

        JsonElement created = await ConfirmAsync(layla, Fields(place), FileOf(
            new FileRow("Points") { Strategy = "مدخل MODEL", HomeAr = "اقرأ معه", HomeEn = "Read together" },
            new FileRow("Waves"),
            new FileRow("Claps") { GoalAr = "يقلد", GoalEn = "Copies" },
            new FileRow("Zips") { SkillArea = "AREA-2" }));

        JsonElement[] items = ItemsOf(created);
        Guid[] goals = [.. items.Select(i => i.GetProperty("goalId").GetGuid())];
        Assert.Equal(goals[0], goals[1]);
        Assert.Equal(3, goals.Distinct().Count());
        Assert.Equal([goals[3]], (await ItemsAsync(layla, $"{Goals}?skillArea={second}")).Select(Id));
        Assert.Equal(new[] { goals[0], goals[2] }.Order(), (await ItemsAsync(layla, $"{Goals}?skillArea={place.SkillArea}")).Select(Id).Order());

        Assert.Equal(4, (await ItemsAsync(layla, Objectives)).Length);
        foreach (JsonElement item in items)
        {
            JsonElement objective = await OnlyObjectiveAsync(layla, item);
            Assert.Equal(item.GetProperty("goalId").GetGuid(), Id(objective.GetProperty("goal")));
            Assert.True(JsonElement.DeepEquals(item.GetProperty("name"), objective.GetProperty("performance")));
            Assert.Equal(("PercentCorrect", 80m), (objective.GetProperty("measurementType").GetString(), objective.GetProperty("target").GetDecimal()));
            Assert.Equal((3, true), (objective.GetProperty("masteryRule").GetProperty("sessions").GetInt32(), objective.GetProperty("masteryRule").GetProperty("consecutive").GetBoolean()));
            Assert.False(objective.GetProperty("isReviewed").GetBoolean());
        }

        JsonElement suggested = await OnlyObjectiveAsync(layla, items[0]);
        Assert.Equal(strategy, Id(suggested.GetProperty("suggestedStrategy")));
        Assert.Equal(("اقرأ معه", "Read together"),
            (suggested.GetProperty("suggestedFamilyActivity").GetProperty("ar").GetString(), suggested.GetProperty("suggestedFamilyActivity").GetProperty("en").GetString()));
        Assert.Equal(JsonValueKind.Null, (await OnlyObjectiveAsync(layla, items[1])).GetProperty("suggestedStrategy").ValueKind);
        Assert.True(JsonElement.DeepEquals(strategies, await GetAsync(layla, Strategies)));
    }

    [Fact]
    public async Task ABlankEnglishGoal_IsTheOneOfTheSameArabicGoal_InTheFileOrTheCatalog_SoThereIsOneGoal()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        await CreateAsync(layla, Goals, new { code = "KNOWN", nameAr = "يتابع", nameEn = "Follows", parentId = place.Domain, attributes = new { skillArea = place.SkillArea } });
        byte[] file = FileOf(
            new FileRow("Points") { GoalEn = null },
            new FileRow("Waves"),
            new FileRow("Claps") { GoalAr = "يتابع", GoalEn = " " },
            new FileRow("Zips") { GoalEn = null, SkillArea = "AREA-2" });

        // Only the goal that has no English anywhere, in its own skill area, gets the Arabic for both.
        JsonElement preview = await PreviewAsync(layla, Fields(place), file);
        Assert.Empty(Lines(preview));
        Assert.Equal(["5 goalEn catalog.checklist_file.english_missing"], Lines(preview, "notices"));
        string[] expected = ["Understands", "Understands", "Follows", "يفهم"];
        Assert.Equal(expected, preview.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("goal").GetProperty("en").GetString()));

        JsonElement[] items = ItemsOf(await ConfirmAsync(layla, Fields(place), file));
        Assert.Equal(expected, items.Select(i => i.GetProperty("goal").GetProperty("en").GetString()));
        Assert.Equal(items[0].GetProperty("goalId").GetGuid(), items[1].GetProperty("goalId").GetGuid());
        Assert.Equal(["Follows", "Understands"], (await ItemsAsync(layla, $"{Goals}?skillArea={place.SkillArea}")).Select(g => g.GetProperty("nameEn").GetString()).Order(StringComparer.Ordinal));
        Assert.Single(await ItemsAsync(layla, $"{Goals}?skillArea={second}"));
    }

    [Fact]
    public async Task TwoEnglishTextsForOneArabicGoal_AreAnError_OfTheLaterRow()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        int[] before = await CountsAsync(layla);

        // The same English in other letters is no other text, and another skill area has its own goals.
        byte[] file = FileOf(
            new FileRow("Points"), new FileRow("Waves") { GoalEn = "UNDERSTANDS" }, new FileRow("Claps") { GoalEn = "Follows" },
            new FileRow("Nods") { GoalEn = null }, new FileRow("Zips") { GoalEn = "Follows", SkillArea = "AREA-2" });
        string[] errors = ["4 goalEn catalog.checklist_file.goal_english_differs"];

        JsonElement preview = await PreviewAsync(layla, Fields(place), file);
        Assert.False(preview.GetProperty("canConfirm").GetBoolean());
        Assert.Equal(errors, Lines(preview));
        Assert.Equal(errors, Lines((await UploadAsync(layla, Load, Fields(place), file, HttpStatusCode.BadRequest)).GetProperty("preview")));
        Assert.Equal(before, await CountsAsync(layla));
    }

    [Fact]
    public async Task ARow_GivesTheSameAsTheSameItemEnteredByHand()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        Guid strategy = await CreateAsync(ahmed, Strategies, Named("MODEL"));

        // In two skill areas, because a skill area has an item once.
        JsonElement hand = Assert.Single(ItemsOf(await SendAsync(layla, HttpMethod.Post, Checklists, new
        {
            code = "HAND", nameAr = "باليد", nameEn = "By hand", attributes = new { discipline = place.Discipline, masteryRule = EightyInThree },
            items = new[]
            {
                new CheckItem
                {
                    Section = new { ar = "القسم أ", en = "Section A" }, Name = new { ar = "بند Points", en = "Points" }, Type = "YesNo", AgeFromMonths = 12, AgeToMonths = 17,
                    SkillArea = second, Goal = new { ar = "يفهم", en = "Understands" }, Strategy = strategy, HomeActivity = new { ar = "اقرأ معه", en = "Read together" },
                },
            },
        }, HttpStatusCode.Created)));
        JsonElement row = Assert.Single(ItemsOf(await ConfirmAsync(layla, Fields(place),
            FileOf(new FileRow("Points") { Strategy = "MODEL", HomeAr = "اقرأ معه", HomeEn = "Read together" }))));

        AssertSameBut(hand, row, "id", "skillArea", "goalId", "objectiveId");
        AssertSameBut(await GetAsync(layla, $"{SkillItems}/{Id(hand)}"), await GetAsync(layla, $"{SkillItems}/{Id(row)}"), Own);
        AssertSameBut(await GetAsync(layla, $"{Goals}/{hand.GetProperty("goalId").GetGuid()}"), await GetAsync(layla, $"{Goals}/{row.GetProperty("goalId").GetGuid()}"), [.. Own, "attributes"]);
        AssertSameBut(await GetAsync(layla, $"{Objectives}/{hand.GetProperty("objectiveId").GetGuid()}"),
            await GetAsync(layla, $"{Objectives}/{row.GetProperty("objectiveId").GetGuid()}"), Own);
    }

    [Fact]
    public async Task AFileWithAnError_CannotBeConfirmed_AndLeavesNothingInTheCatalog()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid domain = await CreateAsync(layla, Domains, Named("ACD"));
        await CreateAsync(layla, SkillAreas, Named("READ", parentId: domain));
        int[] before = await CountsAsync(layla);

        // The first rows are right each time: what they make goes with the rest.
        foreach ((FileRow last, string error) in new[]
                 {
                     (new FileRow("Claps") { SkillArea = "Nothing like it" }, "4 skillArea catalog.checklist_file.skill_area_unknown"),
                     (new FileRow("Claps") { ItemAr = null }, "4 itemAr validation.required"),
                     (new FileRow("Claps") { SkillArea = "READ" }, "4 skillArea catalog.checklist_file.academic_goal"),
                 })
        {
            byte[] file = FileOf(new FileRow("Points"), new FileRow("Waves"), last);
            Assert.False((await PreviewAsync(layla, Fields(place), file)).GetProperty("canConfirm").GetBoolean());
            JsonElement refused = await UploadAsync(layla, Load, Fields(place), file, HttpStatusCode.BadRequest);
            Assert.Equal("catalog.checklists.file_has_errors", refused.GetProperty("code").GetString());
            Assert.Equal([error], Lines(refused.GetProperty("preview")));
            Assert.Equal(before, await CountsAsync(layla));
        }

        JsonElement damaged = await UploadAsync(layla, Load, Fields(place), [1, 2, 3], HttpStatusCode.BadRequest);
        Assert.Equal(["catalog.checklist_file.not_xlsx"], Lines(damaged.GetProperty("preview")));

        // The code of another checklist, which only the checklist itself is wrong about.
        await CreateAsync(layla, Checklists, Checklist(place, "Made by hand"));
        before = await CountsAsync(layla);
        await UploadAsync(layla, Load, Fields(place), FileOf(new FileRow("Points")), HttpStatusCode.Conflict);
        await UploadAsync(layla, $"{Load}/preview", Fields(place), FileOf(new FileRow("Points")), HttpStatusCode.Conflict);
        Assert.Equal(before, await CountsAsync(layla));
        Assert.Empty(await ItemsAsync(layla, $"{Goals}?review=needed"));
    }

    [Fact]
    public async Task ALoad_KeepsNoLevelWords()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        const string words = "severe delay";
        object fields = new
        {
            code = "CHECK", nameAr = "قائمة", nameEn = "Checklist", attributes = new { discipline = place.Discipline, masteryRule = EightyInThree }, levels = new[] { words },
        };

        // The file has no place for them, and beside the file they are not kept.
        JsonElement refused = await UploadAsync(layla, Load, fields, Workbook([.. Header, "Level"], [.. new FileRow("Points").Cells, words]), HttpStatusCode.BadRequest);
        Assert.Equal(["1  catalog.checklist_file.outside_template"], Lines(refused.GetProperty("preview")));
        JsonElement created = await ConfirmAsync(layla, fields, FileOf(new FileRow("Points")));
        foreach (JsonElement read in new[] { created, await VersionAsync(layla, Id(created), 1) })
        {
            Assert.DoesNotContain(words, read.GetRawText(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("level", read.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>What is each entry's own, and the mark that says it was loaded.</summary>
    private static readonly string[] Own =
        ["id", "code", "parentId", "ancestors", "sequence", "links", "references", "reviewedAt", "reviewedBy", "reviewedByName", "createdAt", "version"];

    private static void AssertSameBut(JsonElement hand, JsonElement loaded, params string[] own)
    {
        JsonObject one = JsonNode.Parse(hand.GetRawText())!.AsObject();
        JsonObject other = JsonNode.Parse(loaded.GetRawText())!.AsObject();
        foreach (string name in own)
        {
            Assert.True(one.Remove(name) && other.Remove(name), name);
        }

        Assert.Equal(one.ToJsonString(), other.ToJsonString());
    }
}
