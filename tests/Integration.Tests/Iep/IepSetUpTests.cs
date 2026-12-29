using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 78: a Supervisor sets up a Draft IEP: the Age range, the IEP template and the start. Salem is 10 years
/// old.</summary>
public sealed class IepSetUpTests(ApiFactory factory) : IepTestBase(factory)
{
    private const string TemplateDraftOnly = "iep.ieps.template_draft_only";

    [Fact]
    public async Task TheOptions_AreTheActiveRangesAndTemplates_WithTheirNotes_AndWhichFitTheRange()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid child, Guid teen) = (await AgeRangeAsync(w, "CHILD", 0, 200), await AgeRangeAsync(w, "TEEN", 200, 1200));
        Guid kids = await TemplateAsync(w, "KIDS", child);
        await TemplateAsync(w, "TEENS", teen);
        await TemplateAsync(w, "ANYONE");
        await EditEntryAsync(w, $"{Catalog}/iep-templates/{kids}", a => a["whenToUse"] = new JsonObject { ["ar"] = "للصغار", ["en"] = "For the young" }, ageRanges: [child]);
        JsonElement iep = await DraftAsync(w);

        JsonElement options = await GetAsync(w.Huda, $"{IepUrl(Id(iep))}/set-up");

        Assert.Equal([("CHILD", true), ("TEEN", false)], options.GetProperty("ageRanges").EnumerateArray().Select(r => (Text(r, "code"), Is(r, "holdsAge"))));
        JsonElement[] templates = [.. options.GetProperty("templates").EnumerateArray()];
        Assert.Equal([("STANDARD", true), ("ANYONE", true), ("KIDS", true), ("TEENS", false)], templates.Select(t => (Text(t, "code"), Is(t, "fitsAgeRange"))));
        Assert.Equal([true, false, false, false], templates.Select(t => Is(t, "isStandard")));
        Assert.Equal(("للصغار", "For the young"), Both(templates[2].GetProperty("whenToUse")));
        Assert.True(IsNull(templates[1], "whenToUse"));
        Assert.Equal((10, 6), (templates[2].GetProperty("settings").GetProperty("noticeDays").GetInt32(),
            templates[2].GetProperty("settings").GetProperty("lengthMonths").GetInt32()));
        Assert.Equal(kids, options.GetProperty("ageRangeTemplateId").GetGuid());
    }

    [Fact]
    public async Task EachTemplate_SaysWhichAgeRangesItIsFor_FromTheYoungest_AndNoneMeansEveryAge()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid child, Guid teen) = (await AgeRangeAsync(w, "CHILD", 0, 200), await AgeRangeAsync(w, "TEEN", 200, 1200));
        await TemplateAsync(w, "ANYONE");
        await TemplateAsync(w, "SCHOOL", teen, child);
        await TemplateAsync(w, "TEENS", teen);
        JsonElement iep = await DraftAsync(w);

        JsonElement options = await GetAsync(w.Huda, $"{IepUrl(Id(iep))}/set-up");

        JsonElement[] templates = [.. options.GetProperty("templates").EnumerateArray()];
        Assert.Equal(["STANDARD", "ANYONE", "SCHOOL", "TEENS"], templates.Select(t => Text(t, "code")));
        Assert.Equal([], AgesOf(templates[0]));
        Assert.Equal([], AgesOf(templates[1]));
        Assert.Equal(["Entry CHILD", "Entry TEEN"], AgesOf(templates[2]));
        Assert.Equal(["Entry TEEN"], AgesOf(templates[3]));

        static string[] AgesOf(JsonElement template) => [.. template.GetProperty("ageRanges").EnumerateArray().Select(r => Text(r, "nameEn")!)];
    }

    [Fact]
    public async Task AnotherAgeRange_IsTheChoiceOfTheSupervisor_AndNeverSwitchesTheTemplate()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid child = await AgeRangeAsync(w, "CHILD", 0, 200);
        Guid teen = await AgeRangeAsync(w, "TEEN", 200, 300);
        Guid adult = await AgeRangeAsync(w, "ADULT", 300, 1200);
        await TemplateAsync(w, "KIDS", child);
        Guid teens = await TemplateAsync(w, "TEENS", teen);
        JsonElement draft = await DraftAsync(w);

        JsonElement chosen = await ReadAsync(TryPutAsync(w.Huda, draft, "age-range", new { ageRangeId = teen }, Version(draft)));

        JsonElement iep = chosen.GetProperty("iep");
        Assert.Equal(("TEEN", true, "KIDS"), (Text(iep.GetProperty("ageRange"), "code"), Is(iep.GetProperty("ageRange"), "isChosen"), Text(iep.GetProperty("template"), "code")));
        Assert.Equal(draft.GetProperty("settings").GetRawText(), iep.GetProperty("settings").GetRawText());
        Assert.Equal((teens, "Entry TEENS"), (Id(chosen.GetProperty("otherTemplate")), Text(chosen.GetProperty("otherTemplate"), "nameEn")));

        // A range without a template goes by the standard one. The range of the template it has leaves nothing to ask.
        chosen = await ReadAsync(TryPutAsync(w.Huda, draft, "age-range", new { ageRangeId = adult }));
        Assert.Equal("STANDARD", Text(chosen.GetProperty("otherTemplate"), "code"));
        chosen = await ReadAsync(TryPutAsync(w.Huda, draft, "age-range", new { ageRangeId = child }));
        Assert.True(IsNull(chosen, "otherTemplate"));

        JsonElement[] history = await HistoryAsync(w.Huda, draft);
        Assert.Equal(["AgeRangeChosen", "AgeRangeChosen", "AgeRangeChosen", "Created"], history.Select(h => Text(h, "kind")));
        Assert.Equal([("ageRange", "Entry CHILD", "Entry TEEN")], ChangesOf(history[2]));
    }

    [Fact]
    public async Task AnIepWithoutAnAgeRange_GetsOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid baby = await AgeRangeAsync(w, "BABY", 0, 12);
        JsonElement draft = await DraftAsync(w);
        Assert.True(IsNull(draft, "ageRange"));

        JsonElement chosen = await ReadAsync(TryPutAsync(w.Layla, draft, "age-range", new { ageRangeId = baby }));

        Assert.True(Is(chosen.GetProperty("iep").GetProperty("ageRange"), "isChosen"));
        Assert.True(IsNull(chosen, "otherTemplate"));
        JsonElement line = (await HistoryAsync(w.Huda, draft))[0];
        Assert.Equal("layla", Text(line.GetProperty("by"), "fullName"));
        Assert.Equal([("ageRange", null, "Entry BABY")], ChangesOf(line));

        // An Age range that an IEP was given is in use.
        await SendAsync(w.Layla, HttpMethod.Delete, $"{Catalog}/age-ranges/{baby}", null, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task WhatTheCatalogDoesNotOffer_IsRefused()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid range = await AgeRangeAsync(w, "CHILD", 0, 200);
        Guid template = await TemplateAsync(w, "KIDS");
        JsonElement draft = await DraftAsync(w);

        foreach (Guid other in new[] { template, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.ieps.age_range_not_offered", TryPutAsync(w.Huda, draft, "age-range", new { ageRangeId = other }));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.ieps.template_not_offered", TryPutAsync(w.Huda, draft, "template", new { templateId = range }));
        await AssertInvalidAsync(TryPutAsync(w.Huda, draft, "age-range", new { }), "ageRangeId");
        await AssertInvalidAsync(TryPutAsync(w.Huda, draft, "template", new { }), "templateId");
        Assert.Equal(draft.GetRawText(), (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
    }

    [Fact]
    public async Task AnotherTemplate_BringsItsSettings_ButNotOverThoseChangedByHand_NorOverARuleOfAnObjective()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid template = await TemplateAsync(w, "KIDS");
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        await ObjectiveAsync(w, "CALLS", goal, [w.Entries.Name], a => a["masteryRule"] = new JsonObject { ["sessions"] = 5, ["consecutive"] = true });
        JsonElement draft = await DraftAsync(w);
        await ReadAsync(TryPutAsync(w.Huda, draft, "settings", SettingsWith(draft, s =>
        {
            s["length"] = "Months";
            s["lengthMonths"] = 4;
            s["noticeDays"] = 21;
        })));

        JsonElement iep = await ReadAsync(TryPutAsync(w.Huda, draft, "template", new { templateId = template }));

        Assert.Equal("KIDS", Text(iep.GetProperty("template"), "code"));
        JsonElement settings = iep.GetProperty("settings");
        Assert.Equal(("Months", 4, 21, 3), (Text(settings, "length"), settings.GetProperty("lengthMonths").GetInt32(),
            settings.GetProperty("noticeDays").GetInt32(), settings.GetProperty("graceDays").GetInt32()));
        Assert.Equal(("Required", 5, "Progress"), (Text(settings, "familyRole"), settings.GetProperty("sessionsWithoutImprovement").GetInt32(),
            Assert.Single(Strings(settings, "guardianSees"))));
        Assert.Equal((2, false), MasteryOf(settings));
        Assert.Equal(["length", "noticeDays"], ChangedByHand(iep));

        // LOOKS has no rule of its own, so it goes by the default one of the IEP.
        Assert.Equal([("Entry CALLS", (5, true)), ("Entry LOOKS", (2, false))],
            ObjectivesOf(iep).Select(o => (Text(o.GetProperty("performance"), "en"), MasteryOf(o))));

        JsonElement line = (await HistoryAsync(w.Huda, draft))[0];
        Assert.Equal("TemplateSwitched", Text(line, "kind"));
        (string? Field, string? Before, string? After)[] changes = ChangesOf(line);
        Assert.Equal(("template", "Entry KIDS"), (changes[0].Field, changes[0].After));
        Assert.Contains(("graceDays", "7", "3"), changes);
        Assert.Contains(("masteryRule.consecutive", "true", "false"), changes);
        Assert.DoesNotContain(changes, c => c.Field is "noticeDays" or "length" or "lengthMonths");

        // The one it has already changes nothing.
        await ReadAsync(TryPutAsync(w.Huda, draft, "template", new { templateId = template }));
        Assert.Equal(3, (await HistoryAsync(w.Huda, draft)).Length);
    }

    [Fact]
    public async Task AfterTheDraft_TheTemplateStays_AndTheAgeRangeChangesOnlyWhileTheIepIsActive()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid range = await AgeRangeAsync(w, "TEEN", 200, 1200);
        Guid template = await TemplateAsync(w, "TEENS", range);
        JsonElement iep = await DraftAsync(w);

        await SetStatusAsync(Id(iep), "Active");
        await AssertRefusedAsync(HttpStatusCode.Conflict, TemplateDraftOnly, TryPutAsync(w.Huda, iep, "template", new { templateId = template }));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_draft", TryStartIepAsync(w.Huda, iep));

        // One that ended gives every change the same refusal.
        foreach (string status in new[] { "Completed", "Cancelled" })
        {
            await SetStatusAsync(Id(iep), status);
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryPutAsync(w.Huda, iep, "template", new { templateId = template }));
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryStartIepAsync(w.Huda, iep));
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryPutAsync(w.Huda, iep, "age-range", new { ageRangeId = range }));

        // On an Active IEP there is no template to ask about.
        await SetStatusAsync(Id(iep), "Active");
        JsonElement chosen = await ReadAsync(TryPutAsync(w.Huda, iep, "age-range", new { ageRangeId = range }));
        Assert.Equal("TEEN", Text(chosen.GetProperty("iep").GetProperty("ageRange"), "code"));
        Assert.True(IsNull(chosen, "otherTemplate"));
    }

    [Fact]
    public async Task Start_EndsTheFirstScreenOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement draft = await DraftAsync(w);

        JsonElement started = await ReadAsync(TryStartIepAsync(w.Huda, draft, Version(draft)));

        AssertNow(started, "setUpAt");
        Assert.Equal("Draft", Text(started, "status"));
        Assert.Equal(started.GetRawText(), (await ReadAsync(TryStartIepAsync(w.Layla, draft))).GetRawText());
        Assert.Equal(["SetUp", "Created"], (await HistoryAsync(w.Huda, draft)).Select(h => Text(h, "kind")));

        // The template can still be switched.
        await ReadAsync(TryPutAsync(w.Huda, draft, "template", new { templateId = await TemplateAsync(w, "KIDS") }));
    }
}
