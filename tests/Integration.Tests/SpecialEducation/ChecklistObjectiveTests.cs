using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>What the catalog makes from the items of a checklist for the IEP: a goal for each goal text of a skill area, and
/// one objective for each item with a goal.</summary>
public sealed class ChecklistObjectiveTests(ApiFactory factory) : ChecklistTestBase(factory)
{
    [Fact]
    public async Task AnItemsGoal_BecomesACatalogGoalOfItsSkillArea_SharedByTheItemsWithTheSameText()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        object understands = Text("Understands words");
        JsonElement[] items = ItemsOf(await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place,
            Item(place, "Points") with { Goal = understands },
            Item(place, "Waves") with { Goal = new { ar = " نص Understands words ", en = "Understands words" } },
            Item(place, "Claps") with { Goal = Text("Copies movements") },
            Item(place, "Zips") with { Goal = understands, SkillArea = second },
            Item(place, "Looks")), HttpStatusCode.Created));

        Guid?[] goals = [.. items.Select(i => i.GetProperty("goalId").Deserialize<Guid?>())];
        Assert.Equal(goals[0], goals[1]);
        Assert.Null(goals[4]);
        Assert.Equal(3, goals.OfType<Guid>().Distinct().Count());
        Assert.Equal("Understands words", items[1].GetProperty("goal").GetProperty("en").GetString());

        JsonElement goal = await GetAsync(layla, $"{Goals}/{goals[3]}");
        Assert.Equal(("نص Understands words", "Understands words"), (goal.GetProperty("nameAr").GetString(), goal.GetProperty("nameEn").GetString()));
        Assert.Equal(place.Domain, goal.GetProperty("parentId").GetGuid());
        Assert.Equal([second], goal.GetProperty("references").GetProperty("skillArea").EnumerateArray().Select(Id));
        Assert.Equal(2, (await ItemsAsync(layla, $"{Goals}?skillArea={place.SkillArea}")).Length);

        // The same text in another checklist is the same goal.
        JsonElement other = await SendAsync(layla, HttpMethod.Post, Checklists, new
        {
            code = "OTHER", nameAr = "أخرى", nameEn = "Other", attributes = new { discipline = place.Discipline, masteryRule = EightyInThree },
            items = new[] { Item(place, "Nods") with { Goal = understands } },
        }, HttpStatusCode.Created);
        Assert.Equal(goals[0], Assert.Single(ItemsOf(other)).GetProperty("goalId").GetGuid());

        // A goal's skill area is one of its own domain.
        Guid domain = await CreateAsync(layla, Domains, Named("MOT"));
        await AssertInvalidAsync(layla, Goals, Named("NEW", parentId: domain, attributes: new { skillArea = second }), "attributes.skillArea");
    }

    [Fact]
    public async Task EachItemWithAGoal_GetsOneObjective_WithTheMasteryRule_TheStrategy_AndTheHomeActivity()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid strategy = await CreateAsync(ahmed, Strategies, Named("MODEL"));
        JsonElement[] items = ItemsOf(await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place,
            Item(place, "Points to a picture") with { Goal = Text("Understands"), Strategy = strategy, HomeActivity = Text("Read together") },
            Item(place, "Shares") with { Type = "Rating", Goal = Text("Understands") },
            Item(place, "Looks")), HttpStatusCode.Created));

        using HttpClient mohamed = await MohamedAsync();
        JsonElement objective = await OnlyObjectiveAsync(mohamed, items[0]);
        Assert.Equal(items[0].GetProperty("goalId").GetGuid(), Id(objective.GetProperty("goal")));
        Assert.Equal(items[0].GetProperty("objectiveId").GetGuid(), Id(objective));
        Assert.Equal(("نص Points to a picture", "Points to a picture"), Both(objective.GetProperty("performance")));
        Assert.Equal((80m, "PercentCorrect", 3, true), Measured(objective));
        Assert.Equal(strategy, Id(objective.GetProperty("suggestedStrategy")));
        Assert.Equal("Read together", objective.GetProperty("suggestedFamilyActivity").GetProperty("en").GetString());
        Assert.True(objective.GetProperty("isReviewed").GetBoolean());

        // The form reads back what it sent.
        Assert.Equal(strategy, Id(items[0].GetProperty("strategy")));
        Assert.Equal("Read together", items[0].GetProperty("homeActivity").GetProperty("en").GetString());

        JsonElement plain = await OnlyObjectiveAsync(mohamed, items[1]);
        Assert.Equal((80m, "PercentCorrect", 3, true), Measured(plain));
        Assert.Equal(JsonValueKind.Null, plain.GetProperty("suggestedStrategy").ValueKind);
        Assert.Empty((await GetAsync(mohamed, $"{SkillItems}/{Id(items[2])}/objectives")).EnumerateArray());
        Assert.Equal(2, (await ItemsAsync(layla, Objectives)).Length);
        Assert.Single(await ItemsAsync(layla, Strategies));
    }

    [Fact]
    public async Task AQuantityItem_IsMeasuredAsItself_WithTheSessionsOfTheChecklist_AndItsObjectiveFollowsIt()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem reads = Item(place, "Reads") with
        {
            Type = "Quantity", Goal = Text("Reads fluently"), Unit = new { ar = "كلمة في الدقيقة", en = "words per minute" }, Target = 60, Direction = "HigherIsBetter",
        };
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, reads), HttpStatusCode.Created);
        JsonElement item = Assert.Single(ItemsOf(created));
        reads = reads with { Id = Id(item) };

        JsonElement objective = await OnlyObjectiveAsync(layla, item);
        Assert.Equal((60m, "Quantity", 3, true), Measured(objective));
        Assert.Equal(("القيمة المستهدفة أو أكثر (كلمة في الدقيقة)", "The target or more (words per minute)"), Both(objective.GetProperty("criterion")));

        // Another target, unit and direction, and then another mastery rule: the percent is not for a quantity.
        await SaveAsync(layla, Id(created), place, reads with { Unit = new { ar = "خطأ", en = "mistakes" }, Target = 2.5m, Direction = "LowerIsBetter" });
        objective = await OnlyObjectiveAsync(layla, item);
        Assert.Equal((2.5m, "Quantity", 3, true), Measured(objective));
        Assert.Equal(("القيمة المستهدفة أو أقل (خطأ)", "The target or less (mistakes)"), Both(objective.GetProperty("criterion")));
        await SendAsync(layla, HttpMethod.Put, $"{Checklists}/{Id(created)}",
            Checklist(place, "Speech checklist", masteryRule: new { percent = 90, sessions = 2, consecutive = false }), HttpStatusCode.OK);
        objective = await OnlyObjectiveAsync(layla, item);
        Assert.Equal((2.5m, "Quantity", 2, false), Measured(objective));
        Assert.Equal("The target or less (mistakes)", Both(objective.GetProperty("criterion")).Item2);

        // Of another type it is measured by the percent of the checklist, and as a quantity again when it is one again.
        await SaveAsync(layla, Id(created), place, reads with { Type = "YesNo", Unit = null, Target = null, Direction = null });
        objective = await OnlyObjectiveAsync(layla, item);
        Assert.Equal((80m, "PercentCorrect", 3, true), Measured(objective));
        Assert.Equal("At least 80% correct", Both(objective.GetProperty("criterion")).Item2);
        await SaveAsync(layla, Id(created), place, reads);
        objective = await OnlyObjectiveAsync(layla, item);
        Assert.Equal((60m, "Quantity", 3, true), Measured(objective));
        Assert.Equal("The target or more (words per minute)", Both(objective.GetProperty("criterion")).Item2);
        Assert.Single(await ItemsAsync(layla, Objectives));
    }

    [Fact]
    public async Task ATargetEditedOnTheItemsOwnPage_IsTheTargetOfTheObjective_AndItsCriterionNamesNoOtherNumber()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        object unit = new { ar = "كلمة في الدقيقة", en = "words per minute" };
        JsonElement item = Assert.Single(ItemsOf(await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place,
            Item(place, "Reads") with { Type = "Quantity", Goal = Text("Reads fluently"), Unit = unit, Target = 60, Direction = "HigherIsBetter" }), HttpStatusCode.Created)));

        await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{Id(item)}", new
        {
            nameAr = "نص Reads", nameEn = "Reads", parentId = place.SkillArea,
            attributes = new { type = "Quantity", discipline = place.Discipline, unit, target = 75, direction = "HigherIsBetter" },
        }, HttpStatusCode.OK);

        JsonElement objective = await OnlyObjectiveAsync(layla, item);
        Assert.Equal((75m, "Quantity", 3, true), Measured(objective));
        (string? ar, string? en) = Both(objective.GetProperty("criterion"));
        Assert.DoesNotContain($"{ar}{en}", char.IsDigit);
    }

    [Fact]
    public async Task TheCodesTheCatalogGives_AreShortEnoughToReadOut()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem[] items = [.. Enumerable.Range(0, 20).Select(i => Item(place, $"Item {i}") with { Goal = Text($"Goal {i}") })];
        await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, items), HttpStatusCode.Created);

        foreach (string list in new[] { SkillItems, Goals, Objectives })
        {
            string[] codes = [.. Codes(await ItemsAsync(layla, list)).Where(c => c != "GOAL")];
            Assert.Equal(20, codes.Distinct().Count());
            Assert.All(codes, c => Assert.Matches("^CL-[A-HJKMNP-Z2-9]{10}$", c));
        }
    }

    [Fact]
    public async Task AStrategyIsPickedFromTheList_AndNeedsAGoal_LikeTheHomeActivity()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid strategy = await CreateAsync(ahmed, Strategies, Named("MODEL"));
        CheckItem item = Item(place, "Points");

        // Both are kept on the objective, and without a goal there is none.
        await AssertInvalidAsync(layla, Checklists, Checklist(place, item with { Strategy = strategy }), "items[0].strategy");
        await AssertInvalidAsync(layla, Checklists, Checklist(place, item with { HomeActivity = Text("Read") }), "items[0].homeActivity");
        await AssertInvalidAsync(layla, Checklists, Checklist(place, item with { Goal = Text("Understands"), Strategy = place.SkillArea }), "items[0].strategy");
        await AssertInvalidAsync(layla, Checklists, Checklist(place, item with { Goal = new { ar = "يفهم" } }), "items[0].goal.en");
        Assert.Empty(await ItemsAsync(layla, SkillItems));
        Assert.Equal([place.Goal], (await ItemsAsync(layla, Goals)).Select(Id));
    }

    [Fact]
    public async Task AnEditedItem_KeepsItsOneObjective_WhichFollowsIt()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        Guid strategy = await CreateAsync(ahmed, Strategies, Named("MODEL"));
        CheckItem points = Item(place, "Points") with { Goal = Text("Understands"), HomeActivity = Text("Read together") };
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, points), HttpStatusCode.Created);
        JsonElement item = Assert.Single(ItemsOf(created));
        Guid objective = item.GetProperty("objectiveId").GetGuid();
        points = points with { Id = Id(item) };

        points = points with { Name = Text("Points far"), Goal = Text("Follows"), SkillArea = second, Strategy = strategy, HomeActivity = null };
        await SaveAsync(layla, Id(created), place, points);
        JsonElement followed = await OnlyObjectiveAsync(layla, item);
        Assert.Equal(objective, Id(followed));
        Assert.Equal("Points far", followed.GetProperty("performance").GetProperty("en").GetString());
        Assert.Equal("Follows", followed.GetProperty("goal").GetProperty("nameEn").GetString());
        Assert.Equal(strategy, Id(followed.GetProperty("suggestedStrategy")));
        Assert.Equal(JsonValueKind.Null, followed.GetProperty("suggestedFamilyActivity").ValueKind);

        // The goal is of the item's new skill area.
        Guid goal = Id(followed.GetProperty("goal"));
        Assert.Equal([goal], (await ItemsAsync(layla, $"{Goals}?skillArea={second}")).Select(Id));

        // Another mastery rule reaches the objectives the checklist has, with or without its items in the body.
        await SendAsync(layla, HttpMethod.Put, $"{Checklists}/{Id(created)}",
            Checklist(place, "Speech checklist", masteryRule: new { percent = 90, sessions = 2, consecutive = false }), HttpStatusCode.OK);
        Assert.Equal((90m, "PercentCorrect", 2, false), Measured(await OnlyObjectiveAsync(layla, item)));

        // Without a goal the item has no objective to offer; with one again, it is the same objective.
        await SaveAsync(layla, Id(created), place, points with { Goal = null, Strategy = null });
        Assert.Empty((await GetAsync(layla, $"{SkillItems}/{Id(item)}/objectives")).EnumerateArray());
        await SaveAsync(layla, Id(created), place, points);
        JsonElement back = await OnlyObjectiveAsync(layla, item);
        Assert.Equal((objective, 80m), (Id(back), Measured(back).Target));
        Assert.Single(await ItemsAsync(layla, Objectives));
    }

    [Fact]
    public async Task AnEntryEditedOnItsOwnPage_IsNotSetBack_BySavingTheChecklist()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem points = Item(place, "Points") with { Goal = Text("Understands") };
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, points), HttpStatusCode.Created);
        JsonElement item = Assert.Single(ItemsOf(created));

        string url = $"{Objectives}/{item.GetProperty("objectiveId").GetGuid()}";
        JsonElement objective = await GetAsync(layla, url);
        await SendAsync(layla, HttpMethod.Put, url, new
        {
            nameAr = "صياغة أخرى", nameEn = "Other wording", parentId = objective.GetProperty("parentId").GetGuid(), attributes = new
            {
                condition = Text("At home"), criterion = Text("Always"), measurementType = "PercentCorrect", target = 100, masteryRule = new { sessions = 5, consecutive = true },
            },
        }, HttpStatusCode.OK);

        await SaveAsync(layla, Id(created), place, points with { Id = Id(item), Section = Text("Section B") }, Item(place, "Waves"));
        JsonElement read = await OnlyObjectiveAsync(layla, item);
        Assert.Equal("Other wording", read.GetProperty("performance").GetProperty("en").GetString());
        Assert.Equal((100m, "PercentCorrect", 5, true), Measured(read));
    }

    [Fact]
    public async Task AGoal_ForAnItemWhoseSkillAreaWasDeleted_IsRefused()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem points = Item(place, "Points");
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, points), HttpStatusCode.Created);
        Guid item = Id(Assert.Single(ItemsOf(created)));

        // A diagnosis keeps the version as it was, with the skill area the item had.
        await StartDiagnosisAsync(Id(created), 1);
        Guid second = await CreateAsync(layla, SkillAreas, Named("AREA-2", parentId: place.Domain));
        await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{item}", new
        {
            nameAr = "نص Points",
            nameEn = "Points",
            parentId = second,
            attributes = new { type = "YesNo", discipline = place.Discipline },
        }, HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Delete, $"{SkillAreas}/{place.SkillArea}", null, HttpStatusCode.NoContent);

        await AssertRefusedAsync(layla, Id(created), place, "items[0].skillArea", points with { Id = item, Goal = Text("Understands") });
    }

    [Fact]
    public async Task AGoalInTheAcademicDomain_NamesItsSubject()
    {
        using HttpClient layla = await LaylaAsync();
        Guid arabic = await SubjectAsync("ARB");
        Guid domain = await CreateAsync(layla, Domains, Named("ACD"));
        Place place = new(domain, Guid.Empty, await CreateAsync(layla, SkillAreas, Named("READ", parentId: domain)),
            await CreateAsync(layla, $"{Catalog}/disciplines", Named("DISC")));
        CheckItem reads = Item(place, "Reads words") with { Goal = Text("Reads") };

        await AssertInvalidAsync(layla, Checklists, Checklist(place, reads), "items[0].subject");
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, reads with { Subject = arabic }), HttpStatusCode.Created);
        JsonElement item = Assert.Single(ItemsOf(created));
        Assert.Equal(arabic, item.GetProperty("subject").GetGuid());
        Assert.Equal(arabic, (await OnlyObjectiveAsync(layla, item)).GetProperty("goal").GetProperty("subjectId").GetGuid());
    }

    private static (decimal Target, string? Type, int Sessions, bool Consecutive) Measured(JsonElement objective)
    {
        JsonElement rule = objective.GetProperty("masteryRule");
        return (objective.GetProperty("target").GetDecimal(), objective.GetProperty("measurementType").GetString(),
            rule.GetProperty("sessions").GetInt32(), rule.GetProperty("consecutive").GetBoolean());
    }

    private static (string?, string?) Both(JsonElement text) => (text.GetProperty("ar").GetString(), text.GetProperty("en").GetString());
}
