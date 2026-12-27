using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.EducationalFoundation;

namespace Integration.Tests.SpecialEducation;

/// <summary>The IEP templates: the length, periods, sections and settings a new IEP starts with, and never its content.
/// Built by Layla, the Head Supervisor.</summary>
public sealed class IepTemplateTests(ApiFactory factory) : AgeRangeTestBase(factory)
{
    [Fact]
    public async Task AHeadSupervisor_BuildsAndEditsATemplate_AndNobodyElseDoes()
    {
        using HttpClient layla = await LaylaAsync();
        Guid template = await TemplateAsync(layla, "FAMILY");
        await SetStateAsync(layla, $"{Templates}/{await TemplateAsync(layla, "OLD")}", false);
        JsonElement edited = await SendAsync(layla, HttpMethod.Put, $"{Templates}/{template}",
            Template("FAMILY", s => s["noticeDays"] = 30, "Renamed"), HttpStatusCode.OK);
        Assert.Equal("Renamed FAMILY", edited.GetProperty("nameEn").GetString());
        Assert.Equal(30, edited.GetProperty("attributes").GetProperty("noticeDays").GetInt32());

        // An administrator, the Branch Manager, a Supervisor and a care team member read the active ones.
        foreach (HttpClient reader in await ReadersAsync())
        {
            Assert.Equal(["FAMILY", "STANDARD"], Codes(await ItemsAsync(reader, $"{Templates}?status=active")));
            await GetAsync(reader, $"{Templates}/{template}");
            await AssertRefusedAsync(reader);
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, Templates, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Get, $"{Templates}/{template}", null, HttpStatusCode.Forbidden);
        await AssertRefusedAsync(guardian);

        async Task AssertRefusedAsync(HttpClient client)
        {
            await SendAsync(client, HttpMethod.Post, Templates, Template("NEW"), HttpStatusCode.Forbidden);
            foreach (string url in new[] { $"{Templates}/{template}", await StandardUrlAsync(layla) })
            {
                await SendAsync(client, HttpMethod.Put, url, Template("FAMILY"), HttpStatusCode.Forbidden);
                foreach (string action in new[] { "activate", "deactivate", "review" })
                {
                    await SendAsync(client, HttpMethod.Post, $"{url}/{action}", null, HttpStatusCode.Forbidden);
                }
            }
        }
    }

    [Fact]
    public async Task ATemplate_HoldsItsLength_ItsPeriods_ItsSections_ItsRules_WhatTheGuardianSees_AndANote()
    {
        using HttpClient layla = await LaylaAsync();
        Guid template = await CreateAsync(layla, Templates, Template("FULL", s =>
        {
            s["length"] = "Months";
            s["lengthMonths"] = 9;
            s["noticeDays"] = 21;
            s["graceDays"] = 0;
            (s["behaviourPlan"], s["transitionPlan"], s["familyRole"], s["consultation"]) = ("Hidden", "Shown", "Required", "Shown");
            (s["sessionsWithoutImprovement"], s["daysWithoutSession"], s["followUpCheckDays"]) = (5, 30, 60);
            s["masteryRule"] = new JsonObject { ["sessions"] = 4, ["consecutive"] = false };
            s["guardianSees"] = new JsonArray("MedicalInformation", "Progress");
            s["whenToUse"] = new JsonObject { ["ar"] = "للأعمار الصغيرة", ["en"] = "For the youngest" };
        }));

        using HttpClient mohamed = await MohamedAsync();
        JsonElement settings = (await GetAsync(mohamed, $"{Templates}/{template}")).GetProperty("attributes");
        Assert.Equal(
            "length=Months lengthMonths=9 noticeDays=21 graceDays=0 behaviourPlan=Hidden transitionPlan=Shown familyRole=Required consultation=Shown "
            + "sessionsWithoutImprovement=5 daysWithoutSession=30 followUpCheckDays=60 masteryRule=4,False guardianSees=Progress,MedicalInformation "
            + "whenToUse=For the youngest",
            Line(settings));

        foreach ((string field, JsonNode? wrong) in new (string, JsonNode?)[]
                 {
                     ("length", null), ("length", "Forever"), ("lengthMonths", null), ("lengthMonths", 0), ("noticeDays", null), ("noticeDays", -1),
                     ("graceDays", null), ("behaviourPlan", null), ("transitionPlan", "Optional"), ("familyRole", true), ("consultation", null),
                     ("sessionsWithoutImprovement", 0), ("daysWithoutSession", 1.5), ("followUpCheckDays", -28), ("masteryRule", null),
                     ("masteryRule", new JsonObject { ["sessions"] = 0, ["consecutive"] = true }), ("guardianSees", new JsonArray("Everything")),
                     ("whenToUse", new JsonObject { ["en"] = new string('x', 501) }),
                 })
        {
            await AssertInvalidAsync(layla, Templates, Template("NEW", s =>
            {
                (s["length"], s["lengthMonths"]) = ("Months", 6);
                s[field] = wrong?.DeepClone();
            }), $"attributes.{field}");
        }

        // A length to the end of the academic year is not a number of months.
        await AssertInvalidAsync(layla, Templates, Template("NEW", s => (s["length"], s["lengthMonths"]) = ("EndOfAcademicYear", 6)), "attributes.lengthMonths");
    }

    [Fact]
    public async Task ATemplate_HasNoFieldForTheContentOfAnIep()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid goal = await LinkableAsync(layla, place, "goals", "MINE");
        foreach (string content in new[] { "goals", "objectives", "services", "accommodations", "placement", "sessionsPerWeek", "sessionCount", "sessions" })
        {
            await AssertInvalidAsync(layla, Templates, Template("NEW", s => s[content] = "Anything"), $"attributes.{content}");
            await AssertInvalidAsync(layla, Templates, Named("NEW", attributes: TemplateSettings(), links: new Dictionary<string, Guid[]> { [content] = [goal] }), $"links.{content}");
        }

        // What it reads as is exactly what a template holds.
        string[] settings =
        [
            "behaviourPlan", "consultation", "daysWithoutSession", "familyRole", "followUpCheckDays", "graceDays", "guardianSees", "length", "masteryRule",
            "noticeDays", "sessionsWithoutImprovement", "transitionPlan",
        ];
        JsonElement read = await GetAsync(layla, $"{Templates}/{await TemplateAsync(layla, "PLAIN")}");
        Assert.Equal(settings, read.GetProperty("attributes").EnumerateObject().Select(a => a.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["ageRanges"], read.GetProperty("links").EnumerateObject().Select(l => l.Name));
    }

    [Fact]
    public async Task AnEmptyRuleNumber_TurnsThatRuleOff_AndThereIsNoSchoolWideSettingBehindIt()
    {
        using HttpClient layla = await LaylaAsync();
        foreach (string rule in Rules)
        {
            Guid template = await CreateAsync(layla, Templates, Template($"NO-{rule[..4]}", s => s.Remove(rule), rule));
            JsonElement settings = (await GetAsync(layla, $"{Templates}/{template}")).GetProperty("attributes");
            Assert.False(settings.TryGetProperty(rule, out _));

            // The others stay on, and an edit turns this one on again and off again.
            Assert.Equal(2, Rules.Count(r => settings.TryGetProperty(r, out _)));
            string code = $"NO-{rule[..4]}";
            JsonElement on = await SendAsync(layla, HttpMethod.Put, $"{Templates}/{template}", Template(code, s => s[rule] = 9, rule), HttpStatusCode.OK);
            Assert.Equal(9, on.GetProperty("attributes").GetProperty(rule).GetInt32());
            JsonElement off = await SendAsync(layla, HttpMethod.Put, $"{Templates}/{template}", Template(code, s => s[rule] = null, rule), HttpStatusCode.OK);
            Assert.False(off.GetProperty("attributes").TryGetProperty(rule, out _));
        }

        using HttpClient ahmed = await AhmedAsync();
        string everySetting = (await GetAsync(ahmed, "/api/v1/configuration/settings/effective")).GetRawText();
        foreach (string word in new[] { "WithoutImprovement", "WithoutSession", "followUp", "needsReview", "mastery" })
        {
            Assert.DoesNotContain(word, everySetting, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ATemplateOfSixMonths_WithTheFamilyRoleRequired_IsSaved()
    {
        using HttpClient layla = await LaylaAsync();
        Guid template = await CreateAsync(layla, Templates, Template("FAMILY", s =>
        {
            (s["length"], s["lengthMonths"]) = ("Months", 6);
            s["familyRole"] = "Required";
        }));

        string line = Line((await GetAsync(layla, $"{Templates}/{template}")).GetProperty("attributes"));
        Assert.Contains("length=Months lengthMonths=6 ", line, StringComparison.Ordinal);
        Assert.Contains("familyRole=Required", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneStandardTemplate_IsSeeded_FromTheFirstStart_WithItsValues()
    {
        // The starter seed is off here: an IEP can start without it.
        using HttpClient layla = await LaylaAsync();
        JsonElement standard = Assert.Single(await ItemsAsync(layla, Templates));
        Assert.True(standard.GetProperty("isActive").GetBoolean());
        Assert.False(standard.GetProperty("isReviewed").GetBoolean());
        Assert.Empty(LinkedRanges(standard));
        Assert.Equal(
            "length=EndOfAcademicYear noticeDays=14 graceDays=7 behaviourPlan=Hidden transitionPlan=Hidden familyRole=Hidden consultation=Hidden "
            + "sessionsWithoutImprovement=4 daysWithoutSession=21 followUpCheckDays=28 masteryRule=3,True "
            + "guardianSees=GoalsAndObjectives,Services,Accommodations,Progress,Placement,SupportServices,TransitionPlan,FamilyRole,"
            + "PresentLevel,FamilyPriorities",
            Line(standard.GetProperty("attributes")));

        // Starting again, or with the starter seed, brings no second one and none of the first values back.
        await SendAsync(layla, HttpMethod.Put, $"{Templates}/{Id(standard)}", Template("STANDARD", s => s["graceDays"] = 10), HttpStatusCode.OK);
        await Factory.SeedAsync();
        await StarterSeedTests.SeedStarterAsync(Factory);
        JsonElement after = Assert.Single(await ItemsAsync(layla, Templates));
        Assert.Equal(10, after.GetProperty("attributes").GetProperty("graceDays").GetInt32());
    }

    [Fact]
    public async Task TheStandardTemplate_IsEdited_ButNeverDeactivated_Deleted_OrLinkedToAnAgeRange()
    {
        using HttpClient layla = await LaylaAsync();
        Guid range = await RangeAsync(layla, "YOUNG", 0, 36);
        string url = await StandardUrlAsync(layla);

        await SendAsync(layla, HttpMethod.Put, url, Template("STANDARD", s => (s["length"], s["lengthMonths"], s["consultation"]) = ("Months", 12, "Shown"), "Ours"), HttpStatusCode.OK);
        string edited = (await GetAsync(layla, url)).GetRawText();
        Assert.Contains("Ours STANDARD", edited, StringComparison.Ordinal);

        JsonElement refused = await SendAsync(layla, HttpMethod.Post, $"{url}/deactivate", null, HttpStatusCode.Conflict);
        Assert.Equal("catalog.iep_templates.standard_always_active", refused.GetProperty("code").GetString());
        JsonElement kept = await SendAsync(layla, HttpMethod.Delete, url, null, HttpStatusCode.Conflict);
        Assert.Equal("catalog.iep_templates.standard_not_deleted", kept.GetProperty("code").GetString());
        JsonElement unlinked = await LinkToRangesAsync(layla, url, HttpStatusCode.BadRequest, range);
        Assert.Equal("links.ageRanges", unlinked.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(edited, (await GetAsync(layla, url)).GetRawText());

        // Its code is taken, so nobody makes a second one.
        await SendAsync(layla, HttpMethod.Post, Templates, Template("STANDARD", name: "Second"), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AnotherTemplate_IsDeactivated_AndMadeActiveAgain_AndDeletedWhenNothingUsesIt()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient mohamed = await MohamedAsync();
        string url = $"{Templates}/{await TemplateAsync(layla, "FAMILY")}";

        await SetStateAsync(layla, url, false);
        Assert.Equal(["STANDARD"], Codes(await ItemsAsync(mohamed, $"{Templates}?status=active")));
        await SetStateAsync(layla, url, true);
        Assert.Equal(["FAMILY", "STANDARD"], Codes(await ItemsAsync(mohamed, $"{Templates}?status=active")));

        await SendAsync(mohamed, HttpMethod.Delete, url, null, HttpStatusCode.Forbidden);
        await SendAsync(layla, HttpMethod.Delete, url, null, HttpStatusCode.NoContent);
        Assert.Equal(["STANDARD"], Codes(await ItemsAsync(mohamed, Templates)));
    }

    [Fact]
    public async Task EveryChangeOfATemplate_IsAudited()
    {
        using HttpClient layla = await LaylaAsync();
        Guid range = await RangeAsync(layla, "YOUNG", 0, 36);
        Guid template = await TemplateAsync(layla, "FAMILY");
        string url = $"{Templates}/{template}";
        await SendAsync(layla, HttpMethod.Put, url, Template("FAMILY", s => s["graceDays"] = 10), HttpStatusCode.OK);
        await LinkToRangesAsync(layla, url, HttpStatusCode.OK, range);
        await SetStateAsync(layla, url, false);

        JsonElement[] rows = await ItemsAsync(layla, $"/api/v1/audit?entity=ReferenceDefinition&entityId={template}");
        Assert.All(rows, r => Assert.Equal("layla@masara.test", r.GetProperty("userEmail").GetString()));
        Assert.Equal(["Status", "Links", "Attributes"], rows.Take(3).Select(r => Assert.Single(Texts(r.GetProperty("changedColumns")))));
        Assert.Equal("Create", rows[^1].GetProperty("action").GetString());
    }

    /// <summary>N, D and M.</summary>
    private static readonly string[] Rules = ["sessionsWithoutImprovement", "daysWithoutSession", "followUpCheckDays"];

    private static readonly string[] InOrder =
    [
        "length", "lengthMonths", "noticeDays", "graceDays", "behaviourPlan", "transitionPlan", "familyRole", "consultation", .. Rules,
        "masteryRule", "guardianSees", "whenToUse",
    ];

    /// <summary>The settings in one line, in the order of the form. One that is off or empty is left out.</summary>
    private static string Line(JsonElement settings) => string.Join(' ', InOrder.Where(s => settings.TryGetProperty(s, out _)).Select(s => $"{s}={Text(settings.GetProperty(s))}"));

    private static string Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => string.Join(',', Texts(value)),
        JsonValueKind.Object when value.TryGetProperty("sessions", out JsonElement sessions) => $"{sessions.GetInt32()},{value.GetProperty("consecutive").GetBoolean()}",
        JsonValueKind.Object => value.GetProperty("en").GetString()!,
        _ => value.ToString(),
    };
}
