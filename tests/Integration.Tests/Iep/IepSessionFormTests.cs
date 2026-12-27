using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the session forms that a Draft IEP gets by itself, and those a Supervisor adds and removes.</summary>
public sealed class IepSessionFormTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string AlreadyAdded = "iep.session_forms.already_added";
    private const string NotOffered = "iep.session_forms.not_offered";
    private const string NoForm = "iep.session_forms.not_found";

    [Fact]
    public async Task ADraft_GetsTheFormsOfTheCategory_TheDiagnoses_AndTheDisciplinesOfTheCareTeam_WhateverTheAge()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid old = await AgeRangeAsync(w, "OLD", 1100, 1200);

        // Mohamed is on the care team and signs the section of Speech.
        await FormAsync(w, "BY-SPEECH", w.Entries.Speech);
        Guid otherAge = await FormAsync(w, "BY-SPEECH-OLD", w.Entries.Speech);
        await EditEntryAsync(w, $"{Catalog}/session-forms/{otherAge}", ageRanges: [old]);
        await FormAsync(w, "BY-DIAGNOSIS", w.Entries.Vision, diagnosis: w.World.Catalog.Autism);
        await FormAsync(w, "BY-CATEGORY", w.Entries.Vision, category: w.World.Catalog.Developmental);
        await FormAsync(w, "OF-ADHD", w.Entries.Vision, diagnosis: w.World.Catalog.Adhd);
        await FormAsync(w, "OF-VISION", w.Entries.Vision);
        Guid standard = await FormAsync(w, "STANDARD-SET", w.Entries.Vision);
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{standard}", null, HttpStatusCode.NoContent);
        Guid inactive = await FormAsync(w, "INACTIVE", w.Entries.Speech);
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/session-forms/{inactive}/deactivate", null, HttpStatusCode.OK);

        JsonElement iep = await DraftAsync(w);

        Assert.Equal("BY-CATEGORY BY-DIAGNOSIS BY-SPEECH BY-SPEECH-OLD", FormsOf(iep));
        Assert.All(Forms(iep), f => Assert.True(IsNull(f, "addedBy")));
        JsonElement line = Assert.Single(await HistoryAsync(w.Huda, iep));
        Assert.Contains(("sessionForms", null, "Entry BY-CATEGORY\nEntry BY-DIAGNOSIS\nEntry BY-SPEECH\nEntry BY-SPEECH-OLD"),
            ChangesOf(line).Select(c => (c.Field, c.Before, SortedLines(c.After))));
    }

    [Fact]
    public async Task ASectionSignedByASupervisor_BringsNoDisciplineOfTheCareTeam_ButItsFormsAreOffered()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid form = await FormAsync(w, "BY-SPEECH", w.Entries.Speech);

        JsonElement iep = await DraftWithRatingsAsync(w, (w.Entries.Eye, 4));

        Assert.Empty(Forms(iep));
        Assert.Contains("BY-SPEECH", CodesOf(await FormOfferAsync(w.Huda, iep), "sessionForms"));
        Assert.Equal("BY-SPEECH", FormsOf(await ReadAsync(TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = form }))));
    }

    [Fact]
    public async Task ALaterChangeOfTheCareTeam_LeavesTheForms_AndASupervisorAddsThoseOfItsDisciplines()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await FormAsync(w, "BY-SPEECH", w.Entries.Speech);

        // Psychology is offered to every student, and nobody filled its section. Vision is not offered to this one.
        Guid psychology = await FormAsync(w, "BY-PSYCH", w.Entries.Psychology);
        Guid vision = await FormAsync(w, "BY-VISION", w.Entries.Vision);
        JsonElement iep = await DraftAsync(w);

        await JoinCareTeamAsync(w.World, "rami@masara.test");
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await DrainOutboxAsync();
        Assert.Equal("BY-SPEECH", FormsOf(await OnlyIepAsync(w.Huda, w.Student)));

        JsonElement read = await ReadAsync(TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = psychology }));
        Assert.Equal("BY-PSYCH BY-SPEECH", FormsOf(read));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOffered, TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = vision }));
    }

    [Fact]
    public async Task ASupervisor_AddsAndRemovesAForm_OnADraftAndOnAnActiveIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await FormAsync(w, "BY-SPEECH", w.Entries.Speech);
        JsonElement iep = await DraftAsync(w);
        string url = $"session-forms/{Id(Assert.Single(Forms(iep)))}";
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "session-forms", new { }), "sessionFormId");
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = speech }));

        JsonElement read = await ReadAsync(TryDeleteAsync(w.Huda, iep, url, Version(iep)));
        Assert.Empty(Forms(read));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("SessionFormRemoved", Text(line, "kind"));
        Assert.Equal([("sessionForm", "Entry BY-SPEECH", null)], ChangesOf(line));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoForm, TryDeleteAsync(w.Huda, iep, url));

        await SetStatusAsync(Id(iep), "Active");
        read = await ReadAsync(TryPostAsync(w.Layla, iep, "session-forms", new { sessionFormId = speech }));
        JsonElement added = Assert.Single(Forms(read));
        Assert.Equal("layla", NameOf(added.GetProperty("addedBy")));
        Assert.Equal("SessionFormAdded", Text((await HistoryAsync(w.Huda, iep))[0], "kind"));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);

        // The names are copies, and the catalog keeps the entry.
        await EditEntryAsync(w, $"{Catalog}/session-forms/{speech}", nameEn: "Renamed");
        Assert.Equal("Entry BY-SPEECH", Text(Forms(await OnlyIepAsync(w.Huda, w.Student))[0].GetProperty("sessionForm"), "nameEn"));
        JsonElement refused = await SendAsync(w.Layla, HttpMethod.Delete, $"{Catalog}/session-forms/{speech}", null, HttpStatusCode.Conflict);
        Assert.Contains(refused.GetProperty("usage").EnumerateArray(), u => Text(u, "kind") == "iep.ieps" && Number(u, "count") == 1);
    }

    [Fact]
    public async Task TheAgeRangeOfTheIep_NarrowsTheOffer_AndTheRestStaysInReach()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid young, Guid old) = (await AgeRangeAsync(w, "YOUNG", 0, 1), await AgeRangeAsync(w, "OLD", 1100, 1200));
        await FormAsync(w, "EVERY-AGE", w.Entries.Speech);
        (Guid forYoung, Guid forOld) = (await FormAsync(w, "FOR-YOUNG", w.Entries.Speech), await FormAsync(w, "FOR-OLD", w.Entries.Speech));
        await EditEntryAsync(w, $"{Catalog}/session-forms/{forYoung}", ageRanges: [young]);
        await EditEntryAsync(w, $"{Catalog}/session-forms/{forOld}", ageRanges: [old]);
        JsonElement iep = await DraftAsync(w);

        // The shared default form is linked to nothing: it is offered, last, and never attached by itself.
        JsonElement offer = await FormOfferAsync(w.Huda, iep);
        Assert.Equal(("EVERY-AGE DEFAULT", "FOR-OLD FOR-YOUNG"), (OfferedCodes(offer, "sessionForms"), OfferedCodes(offer, "otherAges")));
        Assert.DoesNotContain("DEFAULT", FormsOf(iep), StringComparison.Ordinal);
        JsonElement last = offer.GetProperty("sessionForms")[1];
        Assert.True(IsNull(last, "discipline") && !Is(last, "isLinked"));

        await ReadAsync(TryPutAsync(w.Huda, iep, "age-range", new { ageRangeId = young }));
        offer = await FormOfferAsync(w.Huda, iep);
        Assert.Equal(("EVERY-AGE FOR-YOUNG DEFAULT", "FOR-OLD"), (OfferedCodes(offer, "sessionForms"), OfferedCodes(offer, "otherAges")));
        Assert.Equal(1, Number(offer, "otherAgesCount"));

        // One of another age can be added too.
        Guid attached = Id(Forms(iep).Single(f => Text(f.GetProperty("sessionForm"), "code") == "FOR-OLD"));
        await ReadAsync(TryDeleteAsync(w.Huda, iep, $"session-forms/{attached}"));
        Assert.Contains("FOR-OLD", FormsOf(await ReadAsync(TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = forOld }))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyASupervisorChangesThem_AndSeesTheOffer_WhileTheIepIsOpen()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid form = await FormAsync(w, "BY-SPEECH", w.Entries.Speech);
        JsonElement iep = await DraftAsync(w);
        string url = $"session-forms/{Id(Forms(iep)[0])}";

        await AssertOnlySupervisorsAsync(w, iep,
            (HttpMethod.Get, "session-forms/offer", null), (HttpMethod.Post, "session-forms", new { sessionFormId = form }), (HttpMethod.Delete, url, null));

        await SetStatusAsync(Id(iep), "Completed");
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = form }));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryDeleteAsync(w.Huda, iep, url));
    }

    [Fact]
    public async Task TheSameFormAddedTwiceAtOnce_StandsOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid form = await FormAsync(w, "BY-PSYCH", w.Entries.Psychology);
        JsonElement iep = await DraftAsync(w);

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = form }),
            () => TryPostAsync(w.Layla, iep, "session-forms", new { sessionFormId = form }));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, Task.FromResult(answers[1]));
        Assert.Single(Forms(await OnlyIepAsync(w.Huda, w.Student)));
    }

    /// <summary>A session form of a discipline, and of a category or a diagnosis when one is given.</summary>
    private static Task<Guid> FormAsync(SectionWorld w, string code, Guid discipline, Guid? category = null, Guid? diagnosis = null)
    {
        Dictionary<string, Guid> attributes = new() { ["discipline"] = discipline };
        if (category is { } ofCategory)
        {
            attributes["category"] = ofCategory;
        }

        if (diagnosis is { } ofDiagnosis)
        {
            attributes["diagnosis"] = ofDiagnosis;
        }

        return EntryAsync(w, "session-forms", code, attributes: attributes);
    }

    private static Task<JsonElement> FormOfferAsync(HttpClient client, JsonElement iep) => GetAsync(client, $"{IepUrl(Id(iep))}/session-forms/offer");

    private static JsonElement[] Forms(JsonElement iep) => [.. iep.GetProperty("sessionForms").EnumerateArray()];

    private static string FormsOf(JsonElement iep) => string.Join(' ', Forms(iep).Select(f => Text(f.GetProperty("sessionForm"), "code")));

    private static string? SortedLines(string? text) => text is null ? null : string.Join('\n', text.Split('\n').Order(StringComparer.Ordinal));
}
