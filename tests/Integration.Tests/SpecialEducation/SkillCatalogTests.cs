using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.EducationalFoundation;
using Integration.Tests.Students;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// What the educational diagnosis is filled from: disciplines, skill items under domains and skill areas, the standard
/// set and the rating meanings. Layla is the Head Supervisor (the catalog maintainer), Huda is a Supervisor in Riyadh,
/// Mohamed is a specialist (a care team member).
/// </summary>
public sealed class SkillCatalogTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Supervisor = "branch_special_education_supervisor";
    private const string HeadSupervisor = "special_education_supervisor";
    private const string Catalog = "/api/v1/catalog";
    private const string Disciplines = $"{Catalog}/disciplines";
    private const string Domains = $"{Catalog}/domains";
    private const string SkillAreas = $"{Catalog}/skill-areas";
    private const string SkillItems = $"{Catalog}/skill-items";
    private const string StandardSet = $"{Catalog}/standard-set";
    private const string RatingScale = $"{Catalog}/rating-scale";
    private const string RatingMeanings = $"{Catalog}/rating-meanings";

    [Fact]
    public async Task AHeadSupervisor_AddsAndEditsADiscipline_AndFindsItAtOnce()
    {
        using HttpClient layla = await LaylaAsync();

        JsonElement created = await SendAsync(layla, HttpMethod.Post, Disciplines, Named("MUSIC"), HttpStatusCode.Created);
        Assert.True(created.GetProperty("isEffectivelyActive").GetBoolean());
        await SendAsync(layla, HttpMethod.Put, $"{Disciplines}/{Id(created)}", Named("MUSIC", "Renamed"), HttpStatusCode.OK);

        JsonElement found = Assert.Single(await ItemsAsync(layla, $"{Disciplines}?search=renamed"));
        Assert.Equal("Renamed MUSIC", found.GetProperty("nameEn").GetString());
        Assert.True(found.GetProperty("isReviewed").GetBoolean());
    }

    [Fact]
    public async Task EveryoneElse_ChangesNoDiscipline_AndAGuardianDoesNotEvenReadThem()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await DisciplineAsync(layla, "MUSIC");

        foreach (HttpClient reader in await ReadersAsync())
        {
            await SendAsync(reader, HttpMethod.Get, $"{Disciplines}/{discipline}", null, HttpStatusCode.OK);
            await SendAsync(reader, HttpMethod.Post, Disciplines, Named("NEW"), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Put, $"{Disciplines}/{discipline}", Named("MUSIC", "Changed"), HttpStatusCode.Forbidden);
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, Disciplines, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Post, Disciplines, Named("NEW"), HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Put, $"{Disciplines}/{discipline}", Named("MUSIC", "Changed"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TheSeed_HasTheExistingDisciplines_WithSocialStudyHearingAndVision_AllNotReviewed()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        JsonElement[] disciplines = await ItemsAsync(layla, Disciplines);

        Assert.Equal(["BEH", "HEAR", "OT", "PSY", "PT", "SLT", "SOC", "SPED", "SUBJ", "VIS"], Codes(disciplines));
        string NameEn(string code) => disciplines.Single(d => d.GetProperty("code").GetString() == code).GetProperty("nameEn").GetString()!;
        Assert.Equal("Behavioural training (cognitive)", NameEn("PSY"));
        Assert.Equal("Social study", NameEn("SOC"));
        Assert.Equal("Hearing", NameEn("HEAR"));
        Assert.Equal("Vision", NameEn("VIS"));
        AssertUsableAndNotReviewed(disciplines);
    }

    [Fact]
    public async Task AHeadSupervisor_AddsAndEditsDomainsAndSkillAreas_AndNobodyElseDoes()
    {
        using HttpClient layla = await LaylaAsync();
        Guid domain = Id(await SendAsync(layla, HttpMethod.Post, Domains, Named("DOM"), HttpStatusCode.Created));
        Guid area = Id(await SendAsync(layla, HttpMethod.Post, SkillAreas, Named("AREA", parentId: domain), HttpStatusCode.Created));

        await SendAsync(layla, HttpMethod.Put, $"{Domains}/{domain}", Named("DOM", "Renamed"), HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Put, $"{SkillAreas}/{area}", Named("AREA", "Renamed", domain), HttpStatusCode.OK);
        JsonElement read = await SendAsync(layla, HttpMethod.Get, $"{SkillAreas}/{area}", null, HttpStatusCode.OK);
        Assert.Equal("Renamed AREA", read.GetProperty("nameEn").GetString());
        Assert.Equal("Renamed DOM", Assert.Single(read.GetProperty("ancestors").EnumerateArray()).GetProperty("nameEn").GetString());

        // A skill area sits under a domain, and under nothing else.
        await AssertInvalidAsync(layla, SkillAreas, Named("LOOSE"), "parentId");
        await AssertInvalidAsync(layla, SkillAreas, Named("NESTED", parentId: area), "parentId");

        foreach (HttpClient reader in await ReadersAsync())
        {
            await SendAsync(reader, HttpMethod.Get, $"{SkillAreas}/{area}", null, HttpStatusCode.OK);
            await SendAsync(reader, HttpMethod.Post, Domains, Named("NEW"), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Put, $"{Domains}/{domain}", Named("DOM", "Changed"), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Post, SkillAreas, Named("NEW", parentId: domain), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Put, $"{SkillAreas}/{area}", Named("AREA", "Changed", domain), HttpStatusCode.Forbidden);
        }
    }

    [Theory]
    [InlineData("Rating")]
    [InlineData("YesNo")]
    public async Task ASkillItem_RatedOrAnsweredYesOrNo_IsUsableAsSoonAsItIsSaved_AndCarriesNoQuantityFields(string type)
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);

        JsonElement created = await SendAsync(layla, HttpMethod.Post, SkillItems, Item("ITEM", area, new { type, discipline }), HttpStatusCode.Created);

        Assert.Equal(type, created.GetProperty("attributes").GetProperty("type").GetString());
        Assert.Equal(["discipline", "type"], AttributeNames(created));
        Assert.Equal(["catalog.domain", "catalog.skill_area"], created.GetProperty("ancestors").EnumerateArray().Select(a => a.GetProperty("type").GetString()));
        using HttpClient mohamed = await MohamedAsync();
        JsonElement offered = await SendAsync(mohamed, HttpMethod.Get, $"{SkillItems}/lookup", null, HttpStatusCode.OK);
        Assert.Equal(Id(created), Id(Assert.Single(offered.EnumerateArray())));

        object[] withOne =
        [
            new { type, discipline, unit = new { ar = "مرة", en = "times" } }, new { type, discipline, target = 3 },
            new { type, discipline, direction = "HigherIsBetter" },
        ];
        string[] fields = ["unit", "target", "direction"];
        foreach ((object attributes, string field) in withOne.Zip(fields))
        {
            await AssertInvalidAsync(layla, SkillItems, Item("OTHER", area, attributes), $"attributes.{field}");
        }
    }

    [Fact]
    public async Task AQuantityItem_NeedsAUnit_ATarget_AndADirection()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);
        const string type = "Quantity";
        var unit = new { ar = "مرة في اليوم", en = "per day" };

        await AssertInvalidAsync(layla, SkillItems, Item("Q1", area, new { type, discipline, target = 1, direction = "LowerIsBetter" }), "attributes.unit");
        await AssertInvalidAsync(layla, SkillItems, Item("Q1", area, new { type, discipline, unit, direction = "LowerIsBetter" }), "attributes.target");
        await AssertInvalidAsync(layla, SkillItems, Item("Q1", area, new { type, discipline, unit, target = 1 }), "attributes.direction");
        await AssertInvalidAsync(layla, SkillItems, Item("Q1", area, new { type, discipline, unit, target = 1, direction = "Sideways" }), "attributes.direction");
        Assert.Empty(await ItemsAsync(layla, SkillItems));

        foreach ((string direction, decimal target) in new[] { ("LowerIsBetter", 0m), ("HigherIsBetter", 62.5m) })
        {
            JsonElement created = await SendAsync(layla, HttpMethod.Post, SkillItems,
                Item($"Q-{target:0}", area, new { type, discipline, unit, target, direction }), HttpStatusCode.Created);
            JsonElement saved = (await SendAsync(layla, HttpMethod.Get, $"{SkillItems}/{Id(created)}", null, HttpStatusCode.OK)).GetProperty("attributes");
            Assert.Equal("مرة في اليوم", saved.GetProperty("unit").GetProperty("ar").GetString());
            Assert.Equal(target, saved.GetProperty("target").GetDecimal());
            Assert.Equal(direction, saved.GetProperty("direction").GetString());
        }
    }

    [Fact]
    public async Task ASkillItem_IsOfOneOfTheThreeTypes_InOneSkillArea_AndOneDiscipline()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);
        Guid domain = (await SendAsync(layla, HttpMethod.Get, $"{SkillAreas}/{area}", null, HttpStatusCode.OK)).GetProperty("parentId").GetGuid();
        const string type = "Rating";

        await AssertInvalidAsync(layla, SkillItems, Item("ITEM", area, new { type = "Percent", discipline }), "attributes.type");
        await AssertInvalidAsync(layla, SkillItems, Item("ITEM", area, new { discipline }), "attributes.type");
        await AssertInvalidAsync(layla, SkillItems, Item("ITEM", area, new { type }), "attributes.discipline");
        await AssertInvalidAsync(layla, SkillItems, Item("ITEM", area, new { type, discipline = area }), "attributes.discipline");
        await AssertInvalidAsync(layla, SkillItems, Item("ITEM", domain, new { type, discipline }), "parentId");
        await AssertInvalidAsync(layla, SkillItems, Item("ITEM", null, new { type, discipline }), "parentId");
        Assert.Empty(await ItemsAsync(layla, SkillItems));
    }

    [Fact]
    public async Task ASkillItem_CarriesItsAgesInMonths_OrNone()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);
        const string type = "YesNo";

        JsonElement created = await SendAsync(layla, HttpMethod.Post, SkillItems,
            Item("BABY", area, new { type, discipline, ageFromMonths = 0, ageToMonths = 11 }), HttpStatusCode.Created);
        Assert.Equal(0, created.GetProperty("attributes").GetProperty("ageFromMonths").GetInt32());
        Assert.Equal(11, created.GetProperty("attributes").GetProperty("ageToMonths").GetInt32());

        JsonElement cleared = await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{Id(created)}", Item("BABY", area, new { type, discipline }), HttpStatusCode.OK);
        Assert.Equal(["discipline", "type"], AttributeNames(cleared));

        await AssertInvalidAsync(layla, SkillItems, Item("AGE", area, new { type, discipline, ageFromMonths = 24, ageToMonths = 12 }), "attributes.ageToMonths");
        await AssertInvalidAsync(layla, SkillItems, Item("AGE", area, new { type, discipline, ageFromMonths = 24 }), "attributes.ageToMonths");
        await AssertInvalidAsync(layla, SkillItems, Item("AGE", area, new { type, discipline, ageToMonths = 24 }), "attributes.ageFromMonths");
        await AssertInvalidAsync(layla, SkillItems, Item("AGE", area, new { type, discipline, ageFromMonths = -1, ageToMonths = 24 }), "attributes.ageFromMonths");
        await AssertInvalidAsync(layla, SkillItems, Item("AGE", area, new { type, discipline, ageFromMonths = 1.5, ageToMonths = 24 }), "attributes.ageFromMonths");
    }

    [Fact]
    public async Task SkillItems_AreFoundByDiscipline_Type_Domain_AndSearch()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);
        Guid other = await DisciplineAsync(layla, "OTHER");
        await SendAsync(layla, HttpMethod.Post, SkillItems, Item("A1", area, new { type = "Rating", discipline }), HttpStatusCode.Created);
        await SendAsync(layla, HttpMethod.Post, SkillItems, Item("A2", area, new { type = "YesNo", discipline }), HttpStatusCode.Created);
        await SendAsync(layla, HttpMethod.Post, SkillItems, Item("B1", area, new { type = "Rating", discipline = other }), HttpStatusCode.Created);
        Guid domain = (await SendAsync(layla, HttpMethod.Get, $"{SkillAreas}/{area}", null, HttpStatusCode.OK)).GetProperty("parentId").GetGuid();

        Assert.Equal(["A1", "A2"], Codes(await ItemsAsync(layla, $"{SkillItems}?discipline={discipline}")));
        Assert.Equal(["B1"], Codes(await ItemsAsync(layla, $"{SkillItems}?discipline={other}")));
        Assert.Equal(["A2"], Codes(await ItemsAsync(layla, $"{SkillItems}?type=YesNo")));
        Assert.Equal(["A1", "A2", "B1"], Codes(await ItemsAsync(layla, $"{SkillItems}?ancestorId={domain}")));
        Assert.Equal(["A2"], Codes(await ItemsAsync(layla, $"{SkillItems}?search=a2")));
    }

    [Fact]
    public async Task OnlyAHeadSupervisor_ChangesASkillItem_ToAnotherTypeToo()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);
        var unit = new { ar = "كلمة", en = "words" };
        Guid item = Id(await SendAsync(layla, HttpMethod.Post, SkillItems,
            Item("ITEM", area, new { type = "Quantity", discipline, unit, target = 5, direction = "HigherIsBetter" }), HttpStatusCode.Created));

        foreach (HttpClient reader in await ReadersAsync())
        {
            await SendAsync(reader, HttpMethod.Get, $"{SkillItems}/{item}", null, HttpStatusCode.OK);
            await SendAsync(reader, HttpMethod.Post, SkillItems, Item("NEW", area, new { type = "Rating", discipline }), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Put, $"{SkillItems}/{item}", Item("ITEM", area, new { type = "Rating", discipline }), HttpStatusCode.Forbidden);
        }

        JsonElement rated = await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{item}", Item("ITEM", area, new { type = "Rating", discipline }), HttpStatusCode.OK);
        Assert.Equal(["discipline", "type"], AttributeNames(rated));
    }

    [Fact]
    public async Task AHeadSupervisor_AddsEntriesToTheStandardSet_AndRemovesThem_ByEntryKind()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);
        Guid other = await DisciplineAsync(layla, "OTHER");
        Guid item = await RatingAsync(layla, "ITEM", area, discipline);
        Assert.Empty(await StandardAsync(layla, "disciplines"));
        Assert.Empty(await StandardAsync(layla, "skill-items"));

        foreach (Guid entry in new[] { discipline, other, item, item })
        {
            await SendAsync(layla, HttpMethod.Put, $"{StandardSet}/{entry}", null, HttpStatusCode.NoContent);
        }

        Assert.Equal(["DISC", "OTHER"], await StandardAsync(layla, "disciplines"));
        Assert.Equal(["ITEM"], await StandardAsync(layla, "skill-items"));

        // Removed from the set, and still in the catalog.
        await SendAsync(layla, HttpMethod.Delete, $"{StandardSet}/{other}", null, HttpStatusCode.NoContent);
        await SendAsync(layla, HttpMethod.Delete, $"{StandardSet}/{other}", null, HttpStatusCode.NoContent);
        await SendAsync(layla, HttpMethod.Delete, $"{StandardSet}/{item}", null, HttpStatusCode.NoContent);
        Assert.Equal(["DISC"], await StandardAsync(layla, "disciplines"));
        Assert.Empty(await StandardAsync(layla, "skill-items"));
        await SendAsync(layla, HttpMethod.Get, $"{Disciplines}/{other}", null, HttpStatusCode.OK);

        // Only entries of the special education catalog that are offered to students.
        HttpResponseMessage wrongKind = await layla.PutAsync(TestApi.Url($"{StandardSet}/{area}"), null);
        Assert.Equal(HttpStatusCode.BadRequest, wrongKind.StatusCode);
        Assert.Equal("catalog.standard_set.kind_not_allowed", await wrongKind.CodeAsync());
        await SendAsync(layla, HttpMethod.Put, $"{StandardSet}/{Guid.CreateVersion7()}", null, HttpStatusCode.NotFound);
        await SendAsync(layla, HttpMethod.Delete, $"{StandardSet}/{Guid.CreateVersion7()}", null, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AStandardEntry_StaysInTheSet_WhenItIsEdited()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await DisciplineAsync(layla, "DISC");
        await SendAsync(layla, HttpMethod.Put, $"{StandardSet}/{discipline}", null, HttpStatusCode.NoContent);

        await SendAsync(layla, HttpMethod.Put, $"{Disciplines}/{discipline}", Named("DISC", "Renamed"), HttpStatusCode.OK);

        JsonElement kind = await StandardKindAsync(layla, "disciplines");
        JsonElement entry = Assert.Single(kind.GetProperty("entries").EnumerateArray());
        Assert.Equal("Renamed DISC", entry.GetProperty("nameEn").GetString());
        Assert.True(entry.GetProperty("isReviewed").GetBoolean());
    }

    [Fact]
    public async Task EveryoneElse_ReadsTheStandardSet_AndChangesNothingInIt()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);
        Guid item = await RatingAsync(layla, "ITEM", area, discipline);
        await SendAsync(layla, HttpMethod.Put, $"{StandardSet}/{discipline}", null, HttpStatusCode.NoContent);

        foreach (HttpClient reader in await ReadersAsync())
        {
            await SendAsync(reader, HttpMethod.Put, $"{StandardSet}/{item}", null, HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Delete, $"{StandardSet}/{discipline}", null, HttpStatusCode.Forbidden);
            Assert.Equal(["DISC"], await StandardAsync(reader, "disciplines"));
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, StandardSet, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Get, $"{Disciplines}/{discipline}/standard-skill-items", null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Put, $"{StandardSet}/{item}", null, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TheStandardSkillItems_OfADiscipline_AreItsSkillItemsInTheStandardSet()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid area, Guid discipline) = await PlaceAsync(layla);
        Guid other = await DisciplineAsync(layla, "OTHER");
        Guid standard = await RatingAsync(layla, "STANDARD", area, discipline);
        await RatingAsync(layla, "EXTRA", area, discipline);
        Guid elsewhere = await RatingAsync(layla, "ELSEWHERE", area, other);
        foreach (Guid entry in new[] { discipline, standard, elsewhere })
        {
            await SendAsync(layla, HttpMethod.Put, $"{StandardSet}/{entry}", null, HttpStatusCode.NoContent);
        }

        using HttpClient mohamed = await MohamedAsync();
        JsonElement read = await SendAsync(mohamed, HttpMethod.Get, $"{Disciplines}/{discipline}/standard-skill-items", null, HttpStatusCode.OK);

        JsonElement only = Assert.Single(read.EnumerateArray());
        Assert.Equal(standard, Id(only));
        Assert.Equal("Rating", only.GetProperty("attributes").GetProperty("type").GetString());
        await SendAsync(mohamed, HttpMethod.Get, $"{Disciplines}/{standard}/standard-skill-items", null, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task TheRatingMeanings_AreReadWithTheScale_FromTheFirstStart()
    {
        // The starter seed is off here: the 0 to 10 scale does not wait for it.
        using HttpClient mohamed = await MohamedAsync();

        JsonElement scale = await SendAsync(mohamed, HttpMethod.Get, RatingScale, null, HttpStatusCode.OK);

        Assert.Equal(0, scale.GetProperty("lowest").GetInt32());
        Assert.Equal(10, scale.GetProperty("highest").GetInt32());
        JsonElement[] meanings = [.. scale.GetProperty("meanings").EnumerateArray()];
        Assert.Equal(
            ["0-0 Not shown", "1-3 Full help", "4-6 Partial help", "7-9 With reminders", "10-10 Independent"],
            meanings.Select(m => $"{m.GetProperty("from").GetInt32()}-{m.GetProperty("to").GetInt32()} {m.GetProperty("nameEn").GetString()}"));
        Assert.All(meanings, m => Assert.False(string.IsNullOrWhiteSpace(m.GetProperty("nameAr").GetString())));
        Assert.All(meanings, m => Assert.False(m.GetProperty("isReviewed").GetBoolean()));
    }

    [Fact]
    public async Task AHeadSupervisor_EditsTheTextOfARatingMeaning_AndNobodyElseDoes()
    {
        using HttpClient layla = await LaylaAsync();
        JsonElement partial = await MeaningAsync(layla, 4);
        string url = $"{RatingMeanings}/{Id(partial)}";
        object text = new { nameAr = "يحتاج إلى بعض المساعدة", nameEn = "Some help" };

        foreach (HttpClient reader in await ReadersAsync())
        {
            await SendAsync(reader, HttpMethod.Put, url, text, HttpStatusCode.Forbidden);
            Assert.Equal("Partial help", (await MeaningAsync(reader, 4)).GetProperty("nameEn").GetString());
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, RatingScale, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Put, url, text, HttpStatusCode.Forbidden);

        await SendAsync(layla, HttpMethod.Put, url, text, HttpStatusCode.OK);

        using HttpClient mohamed = await MohamedAsync();
        JsonElement edited = await MeaningAsync(mohamed, 4);
        Assert.Equal("Some help", edited.GetProperty("nameEn").GetString());
        Assert.Equal("يحتاج إلى بعض المساعدة", edited.GetProperty("nameAr").GetString());
        Assert.Equal(6, edited.GetProperty("to").GetInt32());

        // Starting again brings the first text neither back nor in twice.
        await Factory.SeedAsync();
        Assert.Equal("Some help", (await MeaningAsync(mohamed, 4)).GetProperty("nameEn").GetString());
        Assert.Equal(5, (await SendAsync(mohamed, HttpMethod.Get, RatingScale, null, HttpStatusCode.OK)).GetProperty("meanings").GetArrayLength());
    }

    [Fact]
    public async Task TheParts_OfTheRatingScale_AreFixed()
    {
        using HttpClient layla = await LaylaAsync();
        Guid none = Id(await MeaningAsync(layla, 0));

        HttpResponseMessage added = await layla.PostAsJsonAsync(TestApi.Url(RatingMeanings), Named("EXTRA"));
        Assert.Equal(HttpStatusCode.Conflict, added.StatusCode);
        Assert.Equal("catalog.rating_meanings.fixed", await added.CodeAsync());
        HttpResponseMessage moved = await layla.PutAsJsonAsync(TestApi.Url($"{RatingMeanings}/{none}"),
            new { nameAr = "لم تظهر", nameEn = "Not shown", attributes = new { from = 0, to = 5 } });
        Assert.Equal(HttpStatusCode.Conflict, moved.StatusCode);

        Assert.Equal(0, (await MeaningAsync(layla, 0)).GetProperty("to").GetInt32());
        Assert.Equal(5, (await SendAsync(layla, HttpMethod.Get, RatingScale, null, HttpStatusCode.OK)).GetProperty("meanings").GetArrayLength());
    }

    [Fact]
    public async Task ARatingMeaning_IsNeverDeactivatedOrDeleted_SoTheScaleHasAllFive()
    {
        using HttpClient layla = await LaylaAsync();
        JsonElement[] meanings = await ItemsAsync(layla, RatingMeanings);
        Assert.Equal(5, meanings.Length);

        foreach (JsonElement meaning in meanings)
        {
            string url = $"{RatingMeanings}/{Id(meaning)}";
            await SendAsync(layla, HttpMethod.Post, $"{url}/deactivate", null, HttpStatusCode.NotFound);
            await SendAsync(layla, HttpMethod.Post, $"{url}/activate", null, HttpStatusCode.NotFound);
            await SendAsync(layla, HttpMethod.Delete, url, null, HttpStatusCode.MethodNotAllowed);
        }

        Assert.All(await ItemsAsync(layla, RatingMeanings), m => Assert.True(m.GetProperty("isActive").GetBoolean()));
        Assert.Equal(5, (await SendAsync(layla, HttpMethod.Get, RatingScale, null, HttpStatusCode.OK)).GetProperty("meanings").GetArrayLength());
    }

    [Fact]
    public async Task TheSeed_HasTheExistingSkillItems_WithTheirDomainsAndSkillAreas_AllNotReviewed()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        JsonElement[] areas = await ItemsAsync(layla, SkillAreas);
        JsonElement[] items = await ItemsAsync(layla, $"{SkillItems}?search=EVS-");

        Assert.Equal(30, areas.Length);
        Assert.Equal(87, items.Length);
        AssertUsableAndNotReviewed(areas);
        AssertUsableAndNotReviewed(items);
        Guid[] disciplines = [.. (await ItemsAsync(layla, Disciplines)).Select(Id)];
        Guid[] areaIds = [.. areas.Select(Id)];
        Assert.All(items, i => Assert.Contains(i.GetProperty("attributes").GetProperty("discipline").GetGuid(), disciplines));
        Assert.All(items, i => Assert.Contains(i.GetProperty("parentId").GetGuid(), areaIds));

        // Three are quantities, as before; every other one is rated.
        Assert.Equal(["EVS-EPIS", "EVS-INTEL", "EVS-WPM"], Codes(await ItemsAsync(layla, $"{SkillItems}?type=Quantity")));
        Assert.Equal(84, (await ItemsAsync(layla, $"{SkillItems}?type=Rating")).Length);
        JsonElement episodes = items.Single(i => i.GetProperty("code").GetString() == "EVS-EPIS").GetProperty("attributes");
        Assert.Equal("per day", episodes.GetProperty("unit").GetProperty("en").GetString());
        Assert.Equal(1, episodes.GetProperty("target").GetDecimal());
        Assert.Equal("LowerIsBetter", episodes.GetProperty("direction").GetString());

        JsonElement match = items.Single(i => i.GetProperty("code").GetString() == "EVS-MATCH");
        JsonElement details = await SendAsync(layla, HttpMethod.Get, $"{SkillItems}/{Id(match)}", null, HttpStatusCode.OK);
        Assert.Equal(["COG", "EVA-COG-CON"], details.GetProperty("ancestors").EnumerateArray().Select(a => a.GetProperty("code").GetString()));
        Assert.Equal("PSY", details.GetProperty("references").GetProperty("discipline")[0].GetProperty("code").GetString());

        // A seeded item is edited like any other, and seeding again brings nothing back or twice.
        object edited = Item("EVS-MATCH", match.GetProperty("parentId").GetGuid(),
            new { type = "YesNo", discipline = match.GetProperty("attributes").GetProperty("discipline").GetGuid() });
        await SendAsync(layla, HttpMethod.Put, $"{SkillItems}/{Id(match)}", edited, HttpStatusCode.OK);
        await StarterSeedTests.SeedStarterAsync(Factory);
        Assert.Equal(87, (await ItemsAsync(layla, $"{SkillItems}?search=EVS-")).Length);
        Assert.Equal(["EVS-MATCH"], Codes(await ItemsAsync(layla, $"{SkillItems}?type=YesNo&search=EVS-")));
    }

    /// <summary>The meaning of the part of the scale that starts at <paramref name="from"/>.</summary>
    private static async Task<JsonElement> MeaningAsync(HttpClient client, int from) =>
        (await SendAsync(client, HttpMethod.Get, RatingScale, null, HttpStatusCode.OK)).GetProperty("meanings").EnumerateArray()
            .Single(m => m.GetProperty("from").GetInt32() == from);

    private static async Task<Guid> RatingAsync(HttpClient client, string code, Guid skillArea, Guid discipline) =>
        Id(await SendAsync(client, HttpMethod.Post, SkillItems, Item(code, skillArea, new { type = "Rating", discipline }), HttpStatusCode.Created));

    private static async Task<JsonElement> StandardKindAsync(HttpClient client, string segment) =>
        (await SendAsync(client, HttpMethod.Get, StandardSet, null, HttpStatusCode.OK)).GetProperty("kinds").EnumerateArray()
            .Single(k => k.GetProperty("segment").GetString() == segment);

    /// <summary>The codes of one entry kind on the standard set page, in the order given.</summary>
    private static async Task<string[]> StandardAsync(HttpClient client, string segment) =>
        [.. (await StandardKindAsync(client, segment)).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("code").GetString()!)];

    private static object Item(string code, Guid? skillArea, object attributes) =>
        new { code, nameAr = $"مهارة {code}", nameEn = $"Skill {code}", parentId = skillArea, attributes };

    private static string[] AttributeNames(JsonElement entry) =>
        [.. entry.GetProperty("attributes").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    /// <summary>Where a skill item sits: a skill area of a new domain, and a discipline.</summary>
    private static async Task<(Guid SkillArea, Guid Discipline)> PlaceAsync(HttpClient client)
    {
        Guid domain = Id(await SendAsync(client, HttpMethod.Post, Domains, Named("DOM"), HttpStatusCode.Created));
        Guid area = Id(await SendAsync(client, HttpMethod.Post, SkillAreas, Named("AREA", parentId: domain), HttpStatusCode.Created));
        return (area, await DisciplineAsync(client, "DISC"));
    }

    private static async Task AssertInvalidAsync(HttpClient client, string url, object body, string field)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(url), body);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, text);
        Assert.Contains($"\"{field}\"", text, StringComparison.Ordinal);
    }

    /// <summary>Not reviewed, and yet active and offered.</summary>
    private static void AssertUsableAndNotReviewed(IEnumerable<JsonElement> entries) => Assert.All(entries, e =>
    {
        Assert.False(e.GetProperty("isReviewed").GetBoolean());
        Assert.True(e.GetProperty("isEffectivelyActive").GetBoolean());
    });

    private static object Named(string code, string name = "Entry", Guid? parentId = null) =>
        new { code, nameAr = $"مدخل {code}", nameEn = $"{name} {code}", parentId };

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static string[] Codes(IEnumerable<JsonElement> items) =>
        [.. items.Select(i => i.GetProperty("code").GetString()!).Order(StringComparer.Ordinal)];

    private static Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected) =>
        SchoolWorld.SendAsync(client, method, url, body, expected);

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string url)
    {
        string paged = $"{url}{(url.Contains('?', StringComparison.Ordinal) ? '&' : '?')}pageSize=100";
        return [.. (await SendAsync(client, HttpMethod.Get, paged, null, HttpStatusCode.OK)).GetProperty("items").EnumerateArray()];
    }

    private static async Task<Guid> DisciplineAsync(HttpClient client, string code) =>
        Id(await SendAsync(client, HttpMethod.Post, Disciplines, Named(code), HttpStatusCode.Created));

    private async Task<HttpClient> LaylaAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        return await SignInNewUserAsync("layla");
    }

    private Task<HttpClient> MohamedAsync() => Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

    /// <summary>Everyone who reads the catalog and does not maintain it: an administrator, the Branch Manager, a Supervisor
    /// and a care team member.</summary>
    private async Task<HttpClient[]> ReadersAsync()
    {
        HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        return [ahmed, await SaraAsync(), await SignInNewUserAsync("huda", Riyadh), await MohamedAsync()];
    }

    private async Task<HttpClient> GuardianAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000091");
        string token = await Factory.Emails.WaitForTokenAsync("g1700000091@parents.test");
        HttpClient client = Factory.CreateClient();
        await client.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"), new { token, newPassword = NewPassword });
        JsonElement login = await SendAsync(client, HttpMethod.Post, "/api/v1/identity/auth/login/phone",
            new { phone = "0580000091", password = NewPassword }, HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }
}
