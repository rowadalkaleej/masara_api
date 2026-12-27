using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>Which IEP template a new IEP starts on: the default of the Age range that holds the student's age, and the
/// standard template when there is none. Asked by Huda, a Supervisor.</summary>
public sealed class StartingTemplateTests(ApiFactory factory) : AgeRangeTestBase(factory)
{
    [Fact]
    public async Task TheFirstTemplateLinkedToAnAgeRange_IsItsDefault_UntilTheHeadSupervisorMarksAnother()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient huda = await HudaAsync();
        Guid young = await RangeAsync(layla, "YOUNG", 0, 36);
        Guid older = await RangeAsync(layla, "OLDER", 36, 72);
        Assert.Null(await DefaultAsync(huda, young));

        // Neither the order of the codes nor the order they were made in counts, only that of the links.
        Guid a = await TemplateAsync(layla, "AA");
        Guid b = await TemplateAsync(layla, "BB");
        await LinkToRangesAsync(layla, $"{Templates}/{b}", HttpStatusCode.OK, young);
        await LinkToRangesAsync(layla, $"{Templates}/{a}", HttpStatusCode.OK, older, young);
        Assert.Equal((b, a), (await DefaultAsync(huda, young), await DefaultAsync(huda, older)));
        Assert.Equal(["iep-templates AA", "iep-templates BB"], await LinkedToRangeAsync(huda, young));

        // An edit that keeps the link keeps its turn.
        await LinkToRangesAsync(layla, $"{Templates}/{b}", HttpStatusCode.OK, older, young);
        Assert.Equal((b, a), (await DefaultAsync(huda, young), await DefaultAsync(huda, older)));

        // Marked for one range, it is not for the other. Marking it twice is one change.
        await MarkAsync(huda, young, a, HttpStatusCode.Forbidden);
        Assert.Equal(b, await DefaultAsync(huda, young));
        Assert.Equal(a, (await MarkAsync(layla, young, a)).GetProperty("defaultTemplateId").GetGuid());
        await MarkAsync(layla, young, a);
        await MarkAsync(layla, older, b);
        Assert.Equal((a, b), (await DefaultAsync(huda, young), await DefaultAsync(huda, older)));
        await MarkAsync(layla, young, b);
        Assert.Equal((b, b), (await DefaultAsync(huda, young), await DefaultAsync(huda, older)));

        JsonElement[] marks = await ItemsAsync(layla, $"/api/v1/audit?module=catalog&entity=DefaultTemplate&entityId={young}");
        Assert.Equal(["Update", "Create"], marks.Select(m => m.GetProperty("action").GetString()));
        Assert.All(marks, m => Assert.Equal("layla@masara.test", m.GetProperty("userEmail").GetString()));
        Assert.Equal(b, marks[0].GetProperty("newValues").GetProperty("TemplateId").GetGuid());
        Assert.Equal(a, marks[0].GetProperty("oldValues").GetProperty("TemplateId").GetGuid());
    }

    [Fact]
    public async Task OnlyAnActiveTemplateLinkedToTheAgeRange_IsMarkedAsItsDefault()
    {
        using HttpClient layla = await LaylaAsync();
        Guid young = await RangeAsync(layla, "YOUNG", 0, 36);
        Guid linked = await LinkedTemplateAsync(layla, "LINKED", young);
        Guid inactive = await LinkedTemplateAsync(layla, "INACTIVE", young);
        await SetStateAsync(layla, $"{Templates}/{inactive}", false);
        Guid elsewhere = await TemplateAsync(layla, "ELSEWHERE");
        var standard = Guid.Parse((await StandardUrlAsync(layla))[(Templates.Length + 1)..]);

        foreach (Guid template in new[] { inactive, elsewhere, standard })
        {
            Assert.Equal("catalog.age_ranges.template_not_linked", (await MarkAsync(layla, young, template, HttpStatusCode.Conflict)).GetProperty("code").GetString());
        }

        await MarkAsync(layla, young, Guid.CreateVersion7(), HttpStatusCode.Conflict);
        await MarkAsync(layla, linked, linked, HttpStatusCode.NotFound);
        Assert.Equal(linked, await DefaultAsync(layla, young));

        foreach (HttpClient reader in await ReadersAsync())
        {
            await MarkAsync(reader, young, linked, HttpStatusCode.Forbidden);
        }

        using HttpClient guardian = await GuardianAsync();
        await MarkAsync(guardian, young, linked, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task WhenTheDefaultIsDeactivatedOrUnlinked_TheEarliestLinkedActiveOneTakesOver_ElseTheStandardTemplate()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient huda = await HudaAsync();
        Guid young = await RangeAsync(layla, "YOUNG", 0, 36);
        Guid first = await LinkedTemplateAsync(layla, "Z-FIRST", young);
        Guid second = await LinkedTemplateAsync(layla, "M-SECOND", young);
        Guid third = await LinkedTemplateAsync(layla, "A-THIRD", young);
        await MarkAsync(layla, young, third);

        await SetStateAsync(layla, $"{Templates}/{third}", false);
        Assert.Equal((first, "Z-FIRST"), (await DefaultAsync(huda, young), await StartAsync(huda, 12)));
        await SetStateAsync(layla, $"{Templates}/{first}", false);
        Assert.Equal((second, "M-SECOND"), (await DefaultAsync(huda, young), await StartAsync(huda, 12)));

        // The deactivation undone, the mark is still there.
        await SetStateAsync(layla, $"{Templates}/{third}", true);
        await SetStateAsync(layla, $"{Templates}/{first}", true);
        Assert.Equal(third, await DefaultAsync(huda, young));

        // The link removed, the mark is gone with it, and linking again puts the template last.
        await LinkToRangesAsync(layla, $"{Templates}/{third}", HttpStatusCode.OK);
        Assert.Equal(first, await DefaultAsync(huda, young));
        await LinkToRangesAsync(layla, $"{Templates}/{third}", HttpStatusCode.OK, young);
        Assert.Equal(first, await DefaultAsync(huda, young));
        await LinkToRangesAsync(layla, $"{Templates}/{first}", HttpStatusCode.OK);
        Assert.Equal(second, await DefaultAsync(huda, young));

        foreach (Guid template in new[] { second, third })
        {
            await SetStateAsync(layla, $"{Templates}/{template}", false);
        }

        Assert.Null(await DefaultAsync(huda, young));
        Assert.Equal("STANDARD", await StartAsync(huda, 12));
    }

    [Fact]
    public async Task AnIep_StartsOnTheTemplateOfTheAgeRangeThatHoldsTheAge_ElseOnTheStandardTemplate()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient huda = await HudaAsync();
        JsonElement none = await GetAsync(huda, $"{Templates}/starting?ageMonths=12");
        Assert.Equal(JsonValueKind.Null, none.GetProperty("ageRange").ValueKind);
        Assert.Equal("STANDARD", none.GetProperty("template").GetProperty("code").GetString());

        Guid young = await RangeAsync(layla, "YOUNG", 6, 36);
        await RangeAsync(layla, "MIDDLE", 36, 72);
        Guid older = await RangeAsync(layla, "OLDER", 84, 120);
        await LinkedTemplateAsync(layla, "FOR-YOUNG", young);
        await LinkedTemplateAsync(layla, "FOR-OLDER", older);
        await TemplateAsync(layla, "FOR-ALL");

        // The last month before the end is in the range and the end is not: it is the next one's first.
        foreach ((int age, string? range, string template) in new (int, string?, string)[]
                 {
                     (0, null, "STANDARD"), (5, null, "STANDARD"), (6, "YOUNG", "FOR-YOUNG"), (35, "YOUNG", "FOR-YOUNG"), (36, "MIDDLE", "STANDARD"),
                     (72, null, "STANDARD"), (84, "OLDER", "FOR-OLDER"), (120, null, "STANDARD"), (5000, null, "STANDARD"),
                 })
        {
            JsonElement start = await GetAsync(huda, $"{Templates}/starting?ageMonths={age}");
            Assert.Equal(range, start.GetProperty("ageRange") is { ValueKind: JsonValueKind.Object } r ? r.GetProperty("code").GetString() : null);
            Assert.Equal(template, start.GetProperty("template").GetProperty("code").GetString());
        }

        // An inactive range is not given to a new IEP.
        await SetStateAsync(layla, $"{Ranges}/{young}", false);
        Assert.Equal("STANDARD", await StartAsync(huda, 12));

        await SendAsync(huda, HttpMethod.Get, $"{Templates}/starting?ageMonths=-1", null, HttpStatusCode.BadRequest);
        await SendAsync(huda, HttpMethod.Get, $"{Templates}/starting", null, HttpStatusCode.BadRequest);
        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, $"{Templates}/starting?ageMonths=12", null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Get, $"{Templates}/offered", null, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ANewIep_IsOfferedTheActiveTemplates_WithTheirSettings_TheirAgeRanges_AndWhichIsTheDefault()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient huda = await HudaAsync();
        Guid older = await RangeAsync(layla, "OLDER", 36, 72);
        Guid young = await RangeAsync(layla, "YOUNG", 0, 36);
        Guid second = await CreateAsync(layla, Templates, Template("B-FAMILY", s =>
        {
            (s["length"], s["lengthMonths"], s["familyRole"]) = ("Months", 6, "Required");
            s.Remove("daysWithoutSession");
            s.Remove("guardianSees");
            s["whenToUse"] = new System.Text.Json.Nodes.JsonObject { ["ar"] = "للأعمار الصغيرة", ["en"] = "For the youngest" };
        }));
        await LinkedTemplateAsync(layla, "C-OTHER", young);
        await LinkToRangesAsync(layla, $"{Templates}/{second}", HttpStatusCode.OK, older, young);
        await SetStateAsync(layla, $"{Templates}/{await TemplateAsync(layla, "A-OLD")}", false);

        // The standard template first, then by code. The inactive one is not offered.
        JsonElement[] offered = [.. (await GetAsync(huda, $"{Templates}/offered")).EnumerateArray()];
        Assert.Equal(["STANDARD", "B-FAMILY", "C-OTHER"], offered.Select(t => t.GetProperty("code").GetString()));
        Assert.Equal([true, false, false], offered.Select(t => t.GetProperty("isStandard").GetBoolean()));
        Assert.Equal([[], ["YOUNG", "OLDER"], ["YOUNG"]], offered.Select(RangesOf));
        Assert.Equal([[], [older], [young]], offered.Select(t => t.GetProperty("defaultOf").EnumerateArray().Select(r => r.GetGuid()).ToArray()));

        JsonElement settings = offered[1].GetProperty("settings");
        Assert.Equal(("Months", 6), (settings.GetProperty("length").GetString(), settings.GetProperty("lengthMonths").GetInt32()));
        Assert.Equal((14, 7), (settings.GetProperty("noticeDays").GetInt32(), settings.GetProperty("graceDays").GetInt32()));
        string[] sections = ["behaviourPlan", "transitionPlan", "familyRole", "consultation"];
        Assert.Equal(["Hidden", "Hidden", "Required", "Hidden"], sections.Select(s => settings.GetProperty(s).GetString()));
        Assert.Equal(4, settings.GetProperty("sessionsWithoutImprovement").GetInt32());
        Assert.Equal(JsonValueKind.Null, settings.GetProperty("daysWithoutSession").ValueKind);
        Assert.Equal(28, settings.GetProperty("followUpCheckDays").GetInt32());
        Assert.Equal((3, true), (settings.GetProperty("masteryRule").GetProperty("sessions").GetInt32(), settings.GetProperty("masteryRule").GetProperty("consecutive").GetBoolean()));
        Assert.Empty(settings.GetProperty("guardianSees").EnumerateArray());
        Assert.Equal("For the youngest", settings.GetProperty("whenToUse").GetProperty("en").GetString());
        Assert.Equal(10, offered[0].GetProperty("settings").GetProperty("guardianSees").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, offered[0].GetProperty("settings").GetProperty("whenToUse").ValueKind);
    }

    private static async Task<Guid> LinkedTemplateAsync(HttpClient layla, string code, Guid range)
    {
        Guid template = await TemplateAsync(layla, code);
        await LinkToRangesAsync(layla, $"{Templates}/{template}", HttpStatusCode.OK, range);
        return template;
    }

    private static Task<JsonElement> MarkAsync(HttpClient client, Guid range, Guid template, HttpStatusCode expected = HttpStatusCode.OK) =>
        SendAsync(client, HttpMethod.Put, $"{Ranges}/{range}/default-template/{template}", null, expected);

    private static async Task<Guid?> DefaultAsync(HttpClient client, Guid range) =>
        (await GetAsync(client, $"{Ranges}/{range}/links")).GetProperty("defaultTemplateId").Deserialize<Guid?>();

    private static async Task<string?> StartAsync(HttpClient client, int ageMonths) =>
        (await GetAsync(client, $"{Templates}/starting?ageMonths={ageMonths}")).GetProperty("template").GetProperty("code").GetString();

    private async Task<HttpClient> HudaAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "supervisor", "branch_special_education_supervisor", Riyadh);
        return await SignInNewUserAsync("supervisor", Riyadh);
    }
}
