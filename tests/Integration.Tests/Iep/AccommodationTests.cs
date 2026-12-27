using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the accommodations of an IEP, those that a care team member suggests, and what is offered.</summary>
public sealed class AccommodationTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string AlreadyAdded = "iep.accommodations.already_added";
    private const string NotOffered = "iep.accommodations.not_offered";
    private const string NoAccommodation = "iep.accommodations.not_found";
    private const string WaitingKey = "iep.suggestion_waiting";
    private const string Offer = "accommodations/offer";

    [Fact]
    public async Task EachOfTheSixTypes_IsPicked_ForAllSubjectsOrChosenOnes_WithAnOptionalNote()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid maths, Guid arabic) = (await SubjectAsync(w, "MTH"), await SubjectAsync(w, "ARB"));
        string[] types = ["Curriculum", "TeachingMethod", "ClassroomEnvironment", "Homework", "Tests", "AssistiveTechnology"];
        List<Guid> entries = [];
        foreach (string type in types)
        {
            entries.Add(await AccommodationAsync(w, $"A-{type.ToUpperInvariant()}", type));
        }

        JsonElement iep = await DraftAsync(w);
        Assert.Empty(Accommodations(iep));

        // The last type first: the answer has them in the order of the types.
        foreach (Guid entry in entries.AsEnumerable().Reverse().SkipLast(1))
        {
            await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(entry)));
        }

        JsonElement read = await ReadAsync(TryPostAsync(w.Layla, iep, "accommodations", For(entries[0], [maths, arabic, maths], " نص أقصر ")));

        Assert.Equal(types, Accommodations(read).Select(a => Text(a, "type")));
        JsonElement chosen = Accommodations(read)[0];
        Assert.Equal((false, "نص أقصر"), (Is(chosen, "forAllSubjects"), Text(chosen, "note")));
        Assert.Equal(["Subject ARB", "Subject MTH"], SubjectsOf(chosen));
        Assert.True(IsNull(chosen, "suggestion"));
        JsonElement all = Accommodations(read)[1];
        Assert.True(Is(all, "forAllSubjects") && IsNull(all, "note"));
        Assert.Empty(SubjectsOf(all));

        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("AccommodationAdded", "layla"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("subjects", null, "Subject ARB\nSubject MTH"), ("note", null, "نص أقصر")], ChangesOf(line));
        Assert.All(line.GetProperty("changes").EnumerateArray(), c => Assert.Equal("Entry A-CURRICULUM", Text(c.GetProperty("of"), "en")));

        // With nothing else to say, its name is the line.
        line = (await HistoryAsync(w.Huda, iep))[1];
        Assert.Equal([("accommodation", null, "Entry A-TEACHINGMETHOD")], ChangesOf(line));
        Assert.True(IsNull(line.GetProperty("changes")[0], "of"));
        await DrainOutboxAsync();
        Assert.Equal(6, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);
        Assert.Equal(6, await RaisedAsync("IepAccommodationsChanged"));
    }

    [Fact]
    public async Task AnAccommodation_IsChecked()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid maths = await SubjectAsync(w, "MTH");
        Guid closed = await SubjectAsync(w, "OLD");
        await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/education/subjects/{closed}/deactivate", null, HttpStatusCode.OK);
        (Guid time, Guid hidden) = (await AccommodationAsync(w, "TIME"), await AccommodationAsync(w, "HIDDEN", linked: false));
        JsonElement iep = await DraftAsync(w);

        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "accommodations", new { }), "accommodationId", "forAllSubjects");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "accommodations", For(time, [])), "subjectIds");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "accommodations",
            new { accommodationId = time, forAllSubjects = true, subjectIds = new[] { maths } }), "subjectIds");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(time, new string('a', 501))), "note");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOffered, TryPostAsync(w.Huda, iep, "accommodations", ForAll(hidden)));

        // An entry of the catalog that is no subject, and a subject that is no longer active.
        foreach (Guid subject in new[] { time, closed })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.accommodations.subject_not_offered",
                TryPostAsync(w.Huda, iep, "accommodations", For(time, [maths, subject])));
        }

        Assert.Empty(Accommodations(await OnlyIepAsync(w.Huda, w.Student)));
        Assert.Single(await HistoryAsync(w.Huda, iep));
    }

    [Fact]
    public async Task AnAccommodation_StandsOnce_AndIsEditedAndRemoved()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid maths, Guid arabic) = (await SubjectAsync(w, "MTH"), await SubjectAsync(w, "ARB"));
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");
        JsonElement read = await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", For(time, [maths], "10 دقائق")));
        string url = $"accommodations/{Id(Assert.Single(Accommodations(read)))}";

        // For another subject it is edited, and not added a second time.
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, TryPostAsync(w.Huda, iep, "accommodations", For(time, [arabic])));

        // The subject it has stays, also when it is no longer active.
        await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/education/subjects/{maths}/deactivate", null, HttpStatusCode.OK);
        read = await ReadAsync(TryPutAsync(w.Huda, iep, url, Values(false, [maths, arabic], "10 دقائق"), Version(read)));
        Assert.Equal(["Subject ARB", "Subject MTH"], SubjectsOf(Assert.Single(Accommodations(read))));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal([("subjects", "Subject MTH", "Subject ARB\nSubject MTH")], ChangesOf(line));
        Assert.Equal("Entry TIME", Text(line.GetProperty("changes")[0].GetProperty("of"), "en"));

        // The same again is no edit, and a version that is behind is refused.
        await ReadAsync(TryPutAsync(w.Huda, iep, url, Values(false, [arabic, maths], "10 دقائق")));
        Assert.Equal(3, (await HistoryAsync(w.Huda, iep)).Length);
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryPutAsync(w.Huda, iep, url, Values(true, null), Version(iep)));

        read = await ReadAsync(TryPutAsync(w.Huda, iep, url, Values(true, null)));
        Assert.True(Is(Accommodations(read)[0], "forAllSubjects") && IsNull(Accommodations(read)[0], "note"));
        Assert.Equal([("subjects", "Subject ARB\nSubject MTH", null), ("note", "10 دقائق", null)], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));

        read = await ReadAsync(TryDeleteAsync(w.Huda, iep, url));
        Assert.Empty(Accommodations(read));
        line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("AccommodationRemoved", Text(line, "kind"));
        Assert.Equal([("accommodation", "Entry TIME", null)], ChangesOf(line));
        Assert.Equal(4, await RaisedAsync("IepAccommodationsChanged"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoAccommodation, TryDeleteAsync(w.Huda, iep, url));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoAccommodation, TryPutAsync(w.Huda, iep, url, Values(true, null)));

        // It can come back.
        Assert.Single(Accommodations(await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(time)))));
    }

    [Fact]
    public async Task TheSameOneAddedTwiceAtOnce_StandsOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await DraftAsync(w);

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryPostAsync(w.Huda, iep, "accommodations", ForAll(time)), () => TryPostAsync(w.Layla, iep, "accommodations", ForAll(time)));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, Task.FromResult(answers[1]));
        Assert.Single(Accommodations(await OnlyIepAsync(w.Huda, w.Student)));
    }

    [Fact]
    public async Task OnlyASupervisorChangesThem_WhileTheIepIsOpen()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await DraftAsync(w);
        string url = $"accommodations/{Id(Accommodations(await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(time))))[0])}";
        (HttpMethod Method, string Part, object? Body)[] requests =
            [(HttpMethod.Post, "accommodations", ForAll(time)), (HttpMethod.Put, url, Values(true, null)), (HttpMethod.Delete, url, null)];

        await AssertOnlySupervisorsAsync(w, iep, requests);

        await SetStatusAsync(Id(iep), "Completed");
        foreach ((HttpMethod method, string part, object? body) in requests)
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, SendVersionedAsync(w.Huda, method, $"{IepUrl(Id(iep))}/{part}", body, null));
        }

        Assert.False(Is((await OnlyIepAsync(w.Huda, w.Student)).GetProperty("accommodations"), "canSuggest"));
    }

    [Fact]
    public async Task ASuggestedAccommodation_WaitsForASupervisor_AndIsPartOfTheIepOnceApproved()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient sara = await SaraAsync();
        Guid maths = await SubjectAsync(w, "MTH");
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await DraftAsync(w);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.suggestions.care_team_only",
            TryPostAsync(sara, iep, "suggestions/accommodations", ForAll(time)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPostAsync(w.Omar, iep, "suggestions/accommodations", ForAll(time)));

        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", For(time, [maths], "وقت إضافي"), Version(iep)));

        Assert.Empty(Accommodations(read));
        JsonElement suggested = Assert.Single(Accommodations(read, "suggested"));
        JsonElement suggestion = suggested.GetProperty("suggestion");
        Assert.Equal(("Waiting", w.MohamedId), (Text(suggestion, "status"), Id(suggestion.GetProperty("suggestedBy"))));
        Assert.Empty(Suggested(read));

        // It is no edit, and it cannot be edited as an accommodation of the IEP.
        await DrainOutboxAsync();
        Assert.Single(await HistoryAsync(w.Huda, iep));
        Assert.Empty(await ToldAsync(w.Mohamed, ServiceEditedKey));
        Assert.Equal(0, await RaisedAsync("IepAccommodationsChanged"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoAccommodation, TryDeleteAsync(w.Huda, iep, $"accommodations/{Id(suggested)}"));
        await AssertWaitingAsync(w.Huda, WaitingKey, waiting: 1, handled: 0);
        await AssertWaitingAsync(reem, WaitingKey, waiting: 1, handled: 0);

        string url = $"suggestions/{Id(suggestion)}";
        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Post, $"{url}/approve", null), (HttpMethod.Post, $"{url}/reject", new { }));
        read = await ReadAsync(TryPostAsync(w.Layla, iep, $"{url}/approve", null));

        Assert.Empty(Accommodations(read, "suggested"));
        JsonElement added = Assert.Single(Accommodations(read));
        Assert.Equal(("Approved", "وقت إضافي"), (Text(added.GetProperty("suggestion"), "status"), Text(added, "note")));
        Assert.Equal(["Subject MTH"], SubjectsOf(added));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("AccommodationAdded", "layla"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Mohamed, ServiceEditedKey));
        Assert.Equal(1, await RaisedAsync("IepAccommodationsChanged"));
        await AssertWaitingAsync(reem, WaitingKey, waiting: 0, handled: 1);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.suggestions.decided", TryPostAsync(w.Huda, iep, $"{url}/reject", new { }));
    }

    [Fact]
    public async Task ASuggestionForWhatTheIepHas_IsRefused_AndOneThatWaitedStaysToBeRejected()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await DraftAsync(w);
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", ForAll(time)));
        string url = $"suggestions/{Id(Accommodations(read, "suggested")[0].GetProperty("suggestion"))}";

        // A Supervisor adds it without deciding on the suggestion.
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(time)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", ForAll(time)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, TryPostAsync(w.Huda, iep, $"{url}/approve", null));

        read = await OnlyIepAsync(w.Mohamed, w.Student);
        Assert.Single(Accommodations(read));
        Assert.Equal("Waiting", Text(Accommodations(read, "suggested")[0].GetProperty("suggestion"), "status"));
        read = await ReadAsync(TryPostAsync(w.Huda, iep, $"{url}/reject", new { reason = "موجود في الخطة" }));
        JsonElement rejected = Assert.Single(Accommodations(read, "suggested")).GetProperty("suggestion");
        Assert.Equal(("Rejected", "موجود في الخطة"), (Text(rejected, "status"), Text(rejected, "reason")));
        Assert.Single(Accommodations(read));
    }

    [Fact]
    public async Task TheAgeRangeOfTheIep_NarrowsTheOffer_AndTheRestStaysInReach()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        (Guid young, Guid old) = (await AgeRangeAsync(w, "YOUNG", 0, 1), await AgeRangeAsync(w, "OLD", 1100, 1200));
        await AccommodationAsync(w, "EVERY-AGE", "Homework");
        await AccommodationAsync(w, "HIDDEN", linked: false);
        Guid standard = await AccommodationAsync(w, "A-STANDARD", linked: false);
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{standard}", null, HttpStatusCode.NoContent);
        (Guid forYoung, Guid forOld) = (await AccommodationAsync(w, "FOR-YOUNG"), await AccommodationAsync(w, "FOR-OLD"));
        await EditEntryAsync(w, $"{Catalog}/accommodations/{forYoung}", ageRanges: [young]);
        await EditEntryAsync(w, $"{Catalog}/accommodations/{forOld}", ageRanges: [old]);
        JsonElement iep = await DraftAsync(w);

        // Without an Age range, only what is for every age. The linked ones come first.
        JsonElement offer = await GetAsync(w.Mohamed, $"{IepUrl(Id(iep))}/{Offer}");
        Assert.Equal(("EVERY-AGE A-STANDARD", "FOR-OLD FOR-YOUNG"), (OfferedCodes(offer, "accommodations"), OfferedCodes(offer, "otherAges")));
        Assert.Equal([("Homework", true), ("Tests", false)],
            offer.GetProperty("accommodations").EnumerateArray().Select(a => (Text(a, "type"), Is(a, "isLinked"))));

        await ReadAsync(TryPutAsync(w.Huda, iep, "age-range", new { ageRangeId = young }));
        offer = await GetAsync(w.Huda, $"{IepUrl(Id(iep))}/{Offer}");
        Assert.Equal(("EVERY-AGE FOR-YOUNG A-STANDARD", "FOR-OLD"), (OfferedCodes(offer, "accommodations"), OfferedCodes(offer, "otherAges")));
        Assert.Equal(1, Number(offer, "otherAgesCount"));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(forOld)));

        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.suggestions.care_team_only", sara.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/{Offer}")));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, w.Omar.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/{Offer}")));
    }

    [Fact]
    public async Task AnAccommodationAndItsSubjects_KeepTheirNames_AndCannotBeDeleted()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid maths = await SubjectAsync(w, "MTH");
        (Guid time, Guid waiting) = (await AccommodationAsync(w, "TIME"), await AccommodationAsync(w, "WAITING"));
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", For(time, [maths])));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", ForAll(waiting)));

        await EditEntryAsync(w, $"{Catalog}/accommodations/{time}", nameEn: "Renamed");
        Assert.Equal("Entry TIME", Text(Accommodations(await OnlyIepAsync(w.Huda, w.Student))[0].GetProperty("accommodation"), "nameEn"));

        foreach ((HttpClient client, string url) in new[]
        {
            (w.Layla, $"{Catalog}/accommodations/{time}"), (w.Layla, $"{Catalog}/accommodations/{waiting}"), (w.Ahmed, $"/api/v1/education/subjects/{maths}"),
        })
        {
            JsonElement refused = await SendAsync(client, HttpMethod.Delete, url, null, HttpStatusCode.Conflict);
            Assert.Contains(refused.GetProperty("usage").EnumerateArray(), u => Text(u, "kind") == "iep.ieps" && Number(u, "count") == 1);
        }
    }

    private static object ForAll(Guid accommodationId, string? note = null) => new { accommodationId, forAllSubjects = true, note };

    private static object For(Guid accommodationId, Guid[] subjectIds, string? note = null) => new { accommodationId, forAllSubjects = false, subjectIds, note };

    private static object Values(bool forAllSubjects, Guid[]? subjectIds, string? note = null) => new { forAllSubjects, subjectIds, note };

    private static string[] SubjectsOf(JsonElement accommodation) =>
        [.. accommodation.GetProperty("subjects").EnumerateArray().Select(s => Text(s, "nameEn")!)];
}
