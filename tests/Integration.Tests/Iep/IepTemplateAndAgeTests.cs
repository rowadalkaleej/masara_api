using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 78: the Age range and the IEP template a draft starts on, what it copies of them, and what that
/// means for the catalog. Salem was born on 10 March 2016.</summary>
public sealed class IepTemplateAndAgeTests(ApiFactory factory) : IepTestBase(factory)
{
    [Fact]
    public async Task TheAgeIsWorkedOut_OnTheDayTheDraftIsMade_OnTheClockOfTheBranch()
    {
        // 14 years and 3 months on 10 June 2030: 171 months. On the evening before it is 170.
        MoveToDate("2030-06-09", 23);
        using SectionWorld w = await SectionWorldAsync();
        await AgeRangeAsync(w, "YOUNGER", 100, 171);
        Guid older = await AgeRangeAsync(w, "OLDER", 171, 200);
        Guid template = await TemplateAsync(w, "TEENS", older);
        await ApproveForIepAsync(w);

        // 01:00 in Riyadh, when it is still the 9th in UTC.
        MoveToDate("2030-06-10", 1);
        await DrainOutboxAsync();

        using HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        JsonElement iep = await OnlyIepAsync(huda, w.Student);
        Assert.Equal(171, iep.GetProperty("ageInMonths").GetInt32());
        JsonElement range = iep.GetProperty("ageRange");
        Assert.Equal((older, "OLDER", 171, 200, false),
            (Id(range), Text(range, "code"), range.GetProperty("startMonths").GetInt32(), range.GetProperty("endMonths").GetInt32(), Is(range, "isChosen")));
        Assert.Equal(template, Id(iep.GetProperty("template")));

        // 14 days from the approval, not from the draft.
        Assert.Equal("2030-06-23", Text(iep, "activateBy"));

        // Growing older changes nothing on it.
        MoveToDate("2033-01-01", 10);
        using HttpClient later = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        Assert.Equal(iep.GetRawText(), (await OnlyIepAsync(later, w.Student)).GetRawText());
    }

    [Fact]
    public async Task TheDraft_TakesTheSettingsOfTheDefaultTemplateOfTheRange_AndItsRule_AndNothingElse()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid all = await AgeRangeAsync(w, "ALL", 0, 1200);
        await TemplateAsync(w, "FIRST", all);
        Guid marked = await TemplateAsync(w, "MARKED", all);
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/age-ranges/{all}/default-template/{marked}", null, HttpStatusCode.OK);
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);

        JsonElement iep = await DraftAsync(w);

        Assert.Equal("MARKED", Text(iep.GetProperty("template"), "code"));
        JsonElement settings = iep.GetProperty("settings");
        Assert.Equal(("Months", 6, 10, 3), (Text(settings, "length"), settings.GetProperty("lengthMonths").GetInt32(),
            settings.GetProperty("noticeDays").GetInt32(), settings.GetProperty("graceDays").GetInt32()));
        Assert.Equal(("Shown", "Hidden", "Required", "Shown"),
            (Text(settings, "behaviourPlan"), Text(settings, "transitionPlan"), Text(settings, "familyRole"), Text(settings, "consultation")));
        Assert.Equal((5, 15, 40), (settings.GetProperty("sessionsWithoutImprovement").GetInt32(), settings.GetProperty("daysWithoutSession").GetInt32(),
            settings.GetProperty("followUpCheckDays").GetInt32()));
        Assert.Equal((2, false), MasteryOf(settings));
        Assert.Equal(["Progress"], settings.GetProperty("guardianSees").EnumerateArray().Select(p => p.GetString()));
        Assert.Empty(settings.GetProperty("changedByHand").EnumerateArray());
        Assert.Equal((2, false), MasteryOf(Assert.Single(ObjectivesOf(iep))));
    }

    [Fact]
    public async Task InAGapBetweenTheAgeRanges_TheDraftHasNone_AndStartsOnTheStandardTemplate()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TemplateAsync(w, "BABIES", await AgeRangeAsync(w, "BABY", 0, 12));

        JsonElement iep = await DraftAsync(w);

        Assert.True(IsNull(iep, "ageRange"));
        Assert.Equal("STANDARD", Text(iep.GetProperty("template"), "code"));
        JsonElement settings = iep.GetProperty("settings");
        Assert.Equal(("EndOfAcademicYear", 14, 7), (Text(settings, "length"), settings.GetProperty("noticeDays").GetInt32(), settings.GetProperty("graceDays").GetInt32()));
        Assert.True(IsNull(settings, "lengthMonths"));
        Assert.All(["behaviourPlan", "transitionPlan", "familyRole", "consultation"], section => Assert.Equal("Hidden", Text(settings, section)));
        Assert.Equal((3, true), MasteryOf(settings));
    }

    [Fact]
    public async Task ALaterChangeInTheCatalog_ChangesNothingOnTheIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid range = await AgeRangeAsync(w, "ALL", 0, 1200);
        Guid template = await TemplateAsync(w, "MINE", range);
        Guid objective = await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        JsonElement iep = await DraftAsync(w);

        await EditEntryAsync(w, $"{Catalog}/iep-templates/{template}", a => a["noticeDays"] = 99, "Renamed", [range]);
        await EditEntryAsync(w, $"{Catalog}/domains/{await DomainAsync(w)}", nameEn: "Renamed domain");
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/objectives/{objective}", new
        {
            nameAr = "صياغة أخرى", nameEn = "Another wording", parentId = await GoalAsync(w, "OTHER"),
            attributes = new { condition = new { ar = "أ", en = "a" }, criterion = new { ar = "ب", en = "b" }, target = 5 },
            links = new { skillItems = new[] { w.Entries.Eye } },
        }, HttpStatusCode.OK);

        Assert.Equal(iep.GetRawText(), (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
    }

    [Fact]
    public async Task WhatAnIepUses_CannotBeDeletedInTheCatalog()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid range = await AgeRangeAsync(w, "ALL", 0, 1200);
        Guid objective = await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        await DraftAsync(w);

        foreach (string url in new[] { $"{Catalog}/age-ranges/{range}", $"{Catalog}/objectives/{objective}" })
        {
            JsonElement refused = await SendAsync(w.Layla, HttpMethod.Delete, url, null, HttpStatusCode.Conflict);
            JsonElement usage = Assert.Single(refused.GetProperty("usage").EnumerateArray());
            Assert.Equal(("iep.ieps", 1), (Text(usage, "kind"), usage.GetProperty("count").GetInt32()));
        }

        // Another range that no IEP has.
        await EditEntryAsync(w, $"{Catalog}/age-ranges/{range}", a => a["endMonths"] = 1100);
        await SendAsync(w.Layla, HttpMethod.Delete, $"{Catalog}/age-ranges/{await AgeRangeAsync(w, "OLD", 1100, 1200)}", null, HttpStatusCode.NoContent);
    }
}
