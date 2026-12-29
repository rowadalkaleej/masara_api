using System.Net;
using System.Text.Json;
using Catalog.Contracts;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 87: what a guardian reads of the IEPs of their child, in which term, and who lets them.</summary>
public sealed class GuardianIepTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string Header = "endDate endedOn id startDate status";
    private const string OnlyCancelled = "iep.guardian_view.cancelled_only";
    private const string NeverActivated = "iep.guardian_view.active_only";
    private const string TermNotFound = "iep.guardian_terms.not_found";

    /// <summary>For each part its field in the answer, and the names of all the fields in it. Null for a part with nothing to show yet.</summary>
    private static readonly Dictionary<string, (string Field, string Within)?> Parts = new()
    {
        ["GoalsAndObjectives"] = (
            "goalsAndObjectives",
            "ar baseline baselineOn condition criterion direction domain en measurementType objectives performance status subject target unit"),
        ["Services"] = ("services", "ar en endDate fullName fullNameEn mode provider service sessionMinutes sessionsPerWeek startDate"),
        ["Accommodations"] = ("accommodations", "accommodation ar en forAllSubjects note subjects type"),

        // No session was held yet, so no objective has a latest result with its value and date: GuardianProgressTests has one.
        ["Progress"] = ("progress", "ar domain en goals isMastered latest mastered measurementType objectives of percent performance status subject unit"),
        ["Placement"] = ("placement", "kind periodsPerWeek sharedActivities"),
        ["SupportServices"] = ("supportServices", "activities ar en endDate goal outsideCentre service startDate"),
        ["TransitionPlan"] = ("transitionPlan", "actions description dueDate expectedDate isDone type"),
        ["FamilyRole"] = ("familyRole", "ar contactHow contactHowOften en guidance instruction objective practices"),
        ["SessionDetailsAndNotes"] = null, // on a route of its own, in pages: see the sessions below
        ["BehaviourPlan"] = ("behaviourPlan", "ar behaviour en likelyReason replacementBehaviour strategies whatToDo"),
        ["MedicalInformation"] = ("medicalInformation", "medications needToKnow"),
        ["PresentLevel"] = ("presentLevel", "ar domain en needs strengths"),

        // Each is one text.
        ["FamilyPriorities"] = ("familyPriorities", string.Empty),
        ["StudentViews"] = ("studentViews", string.Empty),
    };

    private static readonly string[] All = [.. CatalogDefinitions.GuardianParts];

    [Fact]
    public async Task EachPart_IsThereWhenItIsOn_AndLeavesNoTraceWhenItIsOff()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await FullAsync(w);

        // A new part of the catalog fails here until somebody decides what it holds for a guardian.
        Assert.Equal(All.Order(StringComparer.Ordinal), Parts.Keys.Order(StringComparer.Ordinal));
        foreach (string part in All)
        {
            JsonElement only = await SeenWithAsync(part);
            Assert.Equal(FieldsWith(part), Fields(only));
            if (Parts[part] is { } shown)
            {
                Assert.Equal((part, shown.Within), (part, NamesWithin(only.GetProperty(shown.Field))));
            }

            string[] others = [.. All.Where(p => p != part)];
            Assert.Equal(FieldsWith(others), Fields(await SeenWithAsync(others)));
        }

        async Task<JsonElement> SeenWithAsync(params string[] parts)
        {
            await ReadAsync(TryShowAsync(w.Huda, iep, parts));
            return Assert.Single(IepsIn(await ReadMineAsync(guardian, w.Student)));
        }
    }

    [Fact]
    public async Task WhatIsForTheStaff_IsNowhereInTheAnswer_WhateverIsOn()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await FullAsync(w);
        await ReadAsync(TryShowAsync(w.Huda, iep, All));
        await ReadAsync(TryPostAsync(w.Huda, iep, "consultations", new { heldOn = InDays(0), participants = "STAFF-WITH", topic = "STAFF-TOPIC", notes = "STAFF-NOTES" }));
        await ReadAsync(TryStopAsync(w.Huda, iep, ObjectiveNamed(iep, "SAYS"), "STAFF-REASON"));

        JsonElement page = await ReadMineAsync(guardian, w.Student);

        string text = page.GetRawText();
        Assert.All(
            ["STAFF-", "Tells a story", "Entry WAITING", "Entry LATER", "canEdit", "priority", "responsible", "pending", "suggest", "consultation"],
            hidden => Assert.DoesNotContain(hidden, text, StringComparison.OrdinalIgnoreCase));
        JsonElement mine = Assert.Single(IepsIn(page));
        Assert.Equal(
            [("Entry LOOKS", "NotStarted"), ("Entry SAYS", "Stopped")],
            mine.GetProperty("goalsAndObjectives").EnumerateArray().SelectMany(g => g.GetProperty("objectives").EnumerateArray())
                .Select(o => (Text(o.GetProperty("performance"), "en"), Text(o, "status"))));

        // A service without dates of its own has those of the IEP, and the family practises only what is worked on.
        JsonElement service = Assert.Single(mine.GetProperty("services").EnumerateArray().ToArray());
        Assert.Equal((Text(mine, "startDate"), Text(mine, "endDate")), (Text(service, "startDate"), Text(service, "endDate")));
        Assert.Equal("Entry LOOKS", Text(Assert.Single(mine.GetProperty("familyRole").GetProperty("practices").EnumerateArray().ToArray()).GetProperty("objective"), "en"));
        Assert.Equal("METHYL-TEST 5 mg", Text(mine.GetProperty("medicalInformation"), "medications"));

        // The medications are in no other part.
        await ReadAsync(TryShowAsync(w.Huda, iep, [.. All.Where(p => p != "MedicalInformation")]));
        Assert.DoesNotContain("METHYL", (await ReadMineAsync(guardian, w.Student)).GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePresentLevelAndTheFamilysPriorities_AreShownByDefault_AndTheStudentsViewsOnceASupervisorSaysSo()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم مبكرا" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "student-views", new { text = "أحب الرسم" }));
        Assert.Empty(IepsIn(await ReadMineAsync(guardian, w.Student)));

        string[] selected = Strings(await ActivationAsync(w.Huda, iep), "guardianSees");
        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100), selected));

        JsonElement mine = await OnlyMineAsync();
        Assert.Equal("النوم مبكرا", Text(mine, "familyPriorities"));
        Assert.Equal("Entry COM", Text(Assert.Single(mine.GetProperty("presentLevel").EnumerateArray().ToArray()).GetProperty("domain"), "en"));
        Assert.False(mine.TryGetProperty("studentViews", out _));

        await ReadAsync(TryShowAsync(w.Huda, iep, "FamilyPriorities", "StudentViews"));
        mine = await OnlyMineAsync();
        Assert.Equal(FieldsWith("FamilyPriorities", "StudentViews"), Fields(mine));
        Assert.Equal("أحب الرسم", Text(mine, "studentViews"));

        // A part that is on and says nothing is not there.
        await ReadAsync(TryPutAsync(w.Huda, iep, "student-views", new { text = "" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "" }));
        Assert.Equal(FieldsWith(), Fields(await OnlyMineAsync()));

        // Each can be off from the activation on.
        await ReadAsync(TryCancelIepAsync(w.Huda, iep));
        iep = await ReadyAsync(w, await ReadAsync(TryMakeDraftAsync(w.Huda, w.Student), HttpStatusCode.Created));
        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100), ["Placement"]));
        Assert.Equal(FieldsWith("Placement"), Fields(await OnlyMineAsync()));

        async Task<JsonElement> OnlyMineAsync() => Assert.Single(IepsIn(await ReadMineAsync(guardian, w.Student)));
    }

    /// <summary>The diagnosis put NAME on the IEP, and neither EYE nor WORDS.</summary>
    [Fact]
    public async Task ThePresentLevel_NamesNoPointThatIsNotOnTheIep_NorWhatIsHiddenInTheDiagnosis()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Submitted diagnosis = await SubmitAsync(w);
        await ApproveAsync(diagnosis);
        await DrainOutboxAsync();
        JsonElement iep = await ReadyAsync(w, await OnlyIepAsync(w.Huda, w.Student));
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100), ["PresentLevel"]));
        JsonElement level = Assert.Single(iep.GetProperty("presentLevel").EnumerateArray().ToArray());
        Assert.Contains("Entry EYE", Text(level.GetProperty("needs"), "en"), StringComparison.Ordinal);

        JsonElement page = await ReadMineAsync(guardian, w.Student);

        JsonElement shown = LevelIn(page);
        Assert.Equal(("مدخل COM", "Entry COM"), Both(shown.GetProperty("domain")));
        Assert.Equal(("يحب الموسيقى.", "يحب الموسيقى."), Both(shown.GetProperty("strengths")));
        Assert.Equal(("جلسات نطق.\nمدخل NAME", "جلسات نطق.\nEntry NAME"), Both(shown.GetProperty("needs")));
        Assert.All(
            ["Entry EYE", "Entry WORDS", "SECRET", "ASD", "Mohamed", w.MohamedId.ToString(), Id(level).ToString(), Id(level.GetProperty("domain")).ToString()],
            hidden => Assert.DoesNotContain(hidden, page.GetRawText(), StringComparison.OrdinalIgnoreCase));

        // What a Supervisor hides in the diagnosis does not come back here.
        await SendAsync(w.Huda, HttpMethod.Put, $"{SectionUrl(diagnosis.Section)}/guardian-visibility", new { isHidden = true }, HttpStatusCode.NoContent);
        shown = LevelIn(await ReadMineAsync(guardian, w.Student));
        Assert.True(IsNull(shown, "strengths"));
        Assert.Equal(("مدخل NAME", "Entry NAME"), Both(shown.GetProperty("needs")));

        // A domain without anything to read is left out, and with the last one the part.
        await ReadAsync(TryPutAsync(w.Huda, iep, $"present-levels/{Id(level)}", new { strengths = new { }, needs = new { en = "Entry EYE" } }));
        Assert.Equal(FieldsWith(), Fields(Assert.Single(IepsIn(await ReadMineAsync(guardian, w.Student)))));

        static JsonElement LevelIn(JsonElement page) => Assert.Single(Assert.Single(IepsIn(page)).GetProperty("presentLevel").EnumerateArray().ToArray());
    }

    [Fact]
    public async Task TheDaysOfAService_AreThoseWithinTheIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        (string? Start, string? End)[] own =
        [
            (InDays(-30), InDays(300)), (InDays(-30), InDays(40)), (InDays(20), InDays(300)), (InDays(20), InDays(40)), (null, null),

            // These two have no day within the IEP.
            (InDays(-30), InDays(-1)), (InDays(101), null),
        ];
        foreach ((string? start, string? end) in own)
        {
            await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: start, endDate: end));
            await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(speech, w.MohamedId, startDate: start, endDate: end)));
        }

        await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), InDays(100), ["Services", "SupportServices"]));

        JsonElement mine = Assert.Single(IepsIn(await ReadMineAsync(guardian, w.Student)));
        (string?, string?)[] shown =
            [(InDays(0), InDays(100)), (InDays(0), InDays(40)), (InDays(20), InDays(100)), (InDays(20), InDays(40)), (InDays(0), InDays(100))];
        Assert.Equal(shown, DaysOf("services"));
        Assert.Equal(shown, DaysOf("supportServices"));

        (string?, string?)[] DaysOf(string part) => [.. mine.GetProperty(part).EnumerateArray().Select(s => (Text(s, "startDate"), Text(s, "endDate")))];
    }

    [Fact]
    public async Task ADraft_LooksLikeNoIepAtAll_AndSoDoesOneWithNothingConfirmed()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        string none = (await ReadMineAsync(guardian, w.Student)).GetRawText();
        Assert.Empty(IepsIn(JsonElement.Parse(none)));

        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        Assert.Equal(none, (await ReadMineAsync(guardian, w.Student)).GetRawText());
        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100), []));
        Assert.Equal(none, (await ReadMineAsync(guardian, w.Student)).GetRawText());

        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement"));
        Assert.Equal((Id(iep), "Active"), Assert.Single(IepsIn(await ReadMineAsync(guardian, w.Student)).Select(i => (Id(i), Text(i, "status")))));
        await ReadAsync(TryShowAsync(w.Huda, iep));
        Assert.Equal(none, (await ReadMineAsync(guardian, w.Student)).GetRawText());
    }

    [Fact]
    public async Task OnlyTheGuardianOfTheChild_ReadsThePage()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        using HttpClient other = await GuardianAsync("0580000002");
        await ActivateAsync(w, await DraftAsync(w));

        Assert.Single(IepsIn(await ReadMineAsync(guardian, w.Student)));
        foreach (HttpClient stranger in new[] { other, w.Huda, w.Layla, w.Omar, w.Mohamed, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, stranger.GetAsync(TestApi.Url(Mine(w.Student))));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, guardian.GetAsync(TestApi.Url(Mine(Guid.CreateVersion7()))));

        // The parent area shows a child only while they are at the school.
        await WithdrawAsync(w.Ahmed, w.Student);
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, guardian.GetAsync(TestApi.Url(Mine(w.Student))));
    }

    [Fact]
    public async Task EveryRouteOfTheStaff_IsNotThereForAGuardian_AndTheirOwnOnlyReads()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        string before = (await OnlyIepAsync(w.Huda, w.Student)).GetRawText();
        ILookup<bool, RouteEndpoint> routes = Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(r => r.RoutePattern.RawText is { } url && url.StartsWith("/api/v1/iep/", StringComparison.Ordinal))
            .ToLookup(r => r.RoutePattern.RawText!.Contains("/my-children/", StringComparison.Ordinal));
        RouteEndpoint[] ofOneIep =
        [
            .. routes[false].Where(r => r.RoutePattern.RawText!.Contains("/ieps/{", StringComparison.Ordinal)
                || r.RoutePattern.RawText.EndsWith("/students/{studentId:guid}/ieps", StringComparison.Ordinal)),
        ];
        Assert.True(ofOneIep.Length > 50, $"Only {ofOneIep.Length} routes were found.");
        Assert.Equal(
            [
                "Iep.GetGuardianIep", "Iep.GetGuardianWeek", "Iep.ListGuardianNextSessions", "Iep.ListGuardianReports", "Iep.ListGuardianSessions",
                "Iep.ListUnopenedReports", "Iep.OpenGuardianReport", "Iep.OpenGuardianSessionFile",
            ],
            routes[true].Select(r => r.Metadata.GetRequiredMetadata<IEndpointNameMetadata>().EndpointName).Order(StringComparer.Ordinal));
        Assert.All(routes[true].SelectMany(r => r.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods), m => Assert.Equal("GET", m));

        List<string> problems = [];
        foreach (RouteEndpoint route in ofOneIep)
        {
            using HttpResponseMessage answer = await ClassAccommodationTests.CallAsync(guardian, route, w.Student, iep);
            string text = await answer.Content.ReadAsStringAsync();
            if (answer.StatusCode != HttpStatusCode.NotFound
                || !text.Contains(IepNotFound, StringComparison.Ordinal) && !text.Contains(StudentIepsNotFound, StringComparison.Ordinal))
            {
                problems.Add($"{ClassAccommodationTests.NameOf(route)}: {(int)answer.StatusCode} {text}");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.Equal(before, (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
    }

    [Fact]
    public async Task ThePageOfTheIeps_HasNoSession_WhateverIsOn_AndNeitherHasARouteOfTheStaff()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));

        // The progress is what the sessions say, so it is the one part that follows them.
        await ReadAsync(TryShowAsync(w.Huda, iep, [.. All.Where(p => p != "Progress")]));
        string before = (await ReadMineAsync(guardian, w.Student)).GetRawText();
        long news = await RaisedAsync("IepVisiblePartsChanged");
        JsonElement service = Assert.Single(SessionServices(iep));
        Guid session = Id((await ItemsAsync(w.Huda, $"{IepUrl(Id(iep))}/{UrlOf(service, "/sessions/undated")}"))[0]);

        // Every day of a week is a school day here, so that tomorrow is one.
        await SchoolWorld.SetSchoolDaysAsync(w.Huda, Riyadh, "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday");
        await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Put, $"/api/v1/iep/sessions/{session}/planned-date", new { plannedDate = InDays(1) }, null));
        await ReadAsync(TryPostAsync(w.Huda, iep, UrlOf(service, "/sessions"), null));
        await ReadAsync(SendVersionedAsync(w.Mohamed, HttpMethod.Post, $"/api/v1/iep/sessions/{session}/start", null, null));
        await ReadAsync(SendVersionedAsync(w.Mohamed, HttpMethod.Post, $"/api/v1/iep/sessions/{session}/sign", new
        {
            record = new
            {
                heldDate = InDays(0), actualMinutes = 45, sessionNote = "SECRET-SESSION-NOTE",
                results = new[] { new { objectiveId = Id(Own(iep, "Counts to ten")), score = 7 } },
            },
        }, null));

        // Neither the day nor the number of sessions is news to them, nor what was recorded, and the page is as it was, but for the objective that has begun.
        string after = (await ReadMineAsync(guardian, w.Student)).GetRawText();
        Assert.Equal(before.Replace("\"NotStarted\"", "\"InProgress\"", StringComparison.Ordinal), after);
        Assert.All(["plannedDate", "heldDate", "totalSessions", "extraSessions", "SECRET", session.ToString()],
            hidden => Assert.DoesNotContain(hidden, after, StringComparison.Ordinal));
        Assert.Equal(news, await RaisedAsync("IepVisiblePartsChanged"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.sessions.not_found",
            SendVersionedAsync(guardian, HttpMethod.Put, $"/api/v1/iep/sessions/{session}/planned-date", new { plannedDate = InDays(2) }, null));
        Assert.Empty(await ItemsAsync(guardian, "/api/v1/iep/sessions/mine"));
        Assert.Empty(await ItemsAsync(guardian, "/api/v1/iep/sessions/mine/needing-action"));
    }

    /// <summary>A field that is added to the answer for the staff does not come along, and one that is added here fails until somebody decides about it.</summary>
    [Fact]
    public async Task TheSessions_HaveTheseFields_AndNoOthers_AndNothingThatIsForTheStaff()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await ReadAsync(TryShowAsync(w.Huda, iep, "SessionDetailsAndNotes"));
        JsonElement[] sessions = await ItemsAsync(w.Huda, $"{IepUrl(Id(iep))}/{UrlOf(Assert.Single(SessionServices(iep)), "/sessions/undated")}");
        string first = $"/api/v1/iep/sessions/{Id(sessions[0])}";
        await ReadAsync(SendVersionedAsync(w.Mohamed, HttpMethod.Post, $"{first}/start", null, null));
        await ReadAsync(SendVersionedAsync(w.Mohamed, HttpMethod.Post, $"{first}/sign", new { record = RecordWith(7) }, null));
        await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Post, $"{first}/changes", new { record = RecordWith(8), reason = "STAFF-CHANGE" }, null));
        await ReadAsync(SendVersionedAsync(
            w.Mohamed, HttpMethod.Post, $"/api/v1/iep/sessions/{Id(sessions[1])}/not-held", new { reason = "Other", text = "STAFF-TEXT" }, null));

        JsonElement page = await GetAsync(guardian, $"{Mine(w.Student)}/{Id(iep)}/sessions");

        JsonElement[] items = [.. page.GetProperty("items").EnumerateArray()];
        Assert.Equal(2, items.Length);
        Assert.All(items, i => Assert.Equal("actualMinutes files heldBy heldDate notHeldReason plannedDate results service sessionNote status", Fields(i)));
        Assert.Equal(
            "actualMinutes ar attempts correct en files fullName fullNameEn heldBy heldDate helpGiven measurementType notHeldReason objective percentage plannedDate quantity results score "
            + "service sessionNote status unit",
            string.Join(' ', items.SelectMany(Names).Distinct().Order(StringComparer.Ordinal)));
        Assert.All(["STAFF-", w.MohamedId.ToString(), Id(sessions[0]).ToString(), "Applied"], hidden => Assert.DoesNotContain(hidden, page.GetRawText(), StringComparison.Ordinal));

        object RecordWith(int score) => new
        {
            heldDate = InDays(0), actualMinutes = 45, sessionNote = "للأسرة", internalNote = "STAFF-NOTE",
            results = new[] { new { objectiveId = Id(Own(iep, "Counts to ten")), score, note = "STAFF-RESULT" } },
        };
    }

    // ---- terms

    [Fact]
    public async Task ThePageOpensOnTheCurrentTerm_AndEarlierOnesStay_WithWhatRanInThem()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        await YearAsync(w, "2029-09-01", "2030-06-30", ("T1", "2029-09-01", "2029-12-20"), ("T2", "2030-01-05", "2030-03-28"), ("T3", "2030-04-07", "2030-06-20"));
        await TwoObjectivesAsync(w);
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Individual"));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Group", endDate: "2030-03-01"));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Individual", startDate: "2030-05-01"));
        iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), "2030-06-30"));
        await ReadAsync(TryStopAsync(w.Huda, iep, ObjectiveNamed(iep, "SAYS")));

        // The first term was over before the IEP. What is planned for later shows in the current term.
        HttpClient guardian = await GuardianAsync(SalemsPhone);
        await AssertPageAsync("T2*", null, "LOOKS SAYS", services: 3);

        // Between two terms, the one that ended stays the current one.
        await MoveAsync("2030-04-02");
        await AssertPageAsync("T2*", null, "LOOKS SAYS", services: 3);

        await MoveAsync("2030-04-07");
        await AssertPageAsync("T3* T2", null, "LOOKS", services: 2);
        await AssertPageAsync("T3* T2", "T2", "LOOKS SAYS", services: 2);

        // After the last one it stays too, also when a term of a year that is only planned has begun.
        await MoveAsync("2030-07-20");
        await AssertPageAsync("T3* T2", null, "LOOKS", services: 2);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            await ReadAsync(TryCompleteAsync(huda, iep));
        }

        await MoveAsync("2030-07-28");
        using HttpClient ahmed = await AhmedAsync();
        Guid next = Id(await SendAsync(ahmed, HttpMethod.Post, Years,
            new { nameAr = "التالي", nameEn = "Next", startDate = "2030-07-22", endDate = "2031-06-30" }, HttpStatusCode.Created));
        await SendAsync(ahmed, HttpMethod.Post, $"{Years}/{next}/terms",
            new { nameAr = "N1", nameEn = "N1", startDate = "2030-07-25", endDate = "2030-12-20" }, HttpStatusCode.OK);
        await AssertPageAsync("T3* T2", null, "LOOKS", services: 2);

        // A Completed IEP stays under the terms in which it was in force. With the next year the page opens on a term without one.
        Guid year = Id((await ListAsync(ahmed, Years)).Single(y => Text(y, "nameEn") == "Year"));
        await SendAsync(ahmed, HttpMethod.Post, $"{Years}/{year}/complete", new { }, HttpStatusCode.OK);
        await SendAsync(ahmed, HttpMethod.Post, $"{Years}/{next}/activate", new { }, HttpStatusCode.OK);
        JsonElement open = await OpenAsync(null);
        Assert.Equal(("N1* T3 T2", 0), (TermsOf(open), IepsIn(open).Length));
        JsonElement completed = Assert.Single(IepsIn(await OpenAsync("T3")));
        Assert.Equal(("Completed", "2030-07-20"), (Text(completed, "status"), Text(completed, "endedOn")));
        await AssertRefusedAsync(HttpStatusCode.NotFound, TermNotFound, guardian.GetAsync(TestApi.Url($"{Mine(w.Student)}?termId={Guid.CreateVersion7()}")));
        guardian.Dispose();

        async Task MoveAsync(string date)
        {
            MoveToDate(date, 10);
            guardian.Dispose();
            Factory.Console.Clear();
            guardian = await GuardianAsync(SalemsPhone);
        }

        async Task<JsonElement> OpenAsync(string? term)
        {
            JsonElement page = await ReadMineAsync(guardian, w.Student);
            return term is null
                ? page
                : await GetAsync(guardian, $"{Mine(w.Student)}?termId={Id(page.GetProperty("terms").EnumerateArray().Single(t => Text(t, "nameEn") == term))}");
        }

        async Task AssertPageAsync(string terms, string? term, string objectives, int services)
        {
            JsonElement page = await OpenAsync(term);
            JsonElement mine = Assert.Single(IepsIn(page));
            string worked = string.Join(' ', mine.GetProperty("goalsAndObjectives").EnumerateArray().SelectMany(g => g.GetProperty("objectives").EnumerateArray())
                .Select(o => Text(o.GetProperty("performance"), "en")!["Entry ".Length..]).Order(StringComparer.Ordinal));
            Assert.Equal((terms, objectives, services), (TermsOf(page), worked, mine.GetProperty("services").GetArrayLength()));
        }
    }

    [Fact]
    public async Task ATermInWhichOnlySomethingHiddenRan_IsNotListed()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        await YearAsync(w, "2029-09-01", "2030-06-30", ("T2", "2030-01-05", "2030-03-28"), ("T3", "2030-04-07", "2030-06-20"));
        JsonElement iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, await DraftAsync(w)), "2030-06-30"));
        Guid second;
        using (HttpClient guardian = await GuardianAsync(SalemsPhone))
        {
            second = (await ReadMineAsync(guardian, w.Student)).GetProperty("termId").GetGuid();
        }

        await ReadAsync(TryCancelIepAsync(w.Huda, iep));
        MoveToDate("2030-04-10", 10);
        Factory.Console.Clear();
        using HttpClient later = await GuardianAsync(SalemsPhone);

        Assert.Equal("T3*", TermsOf(await ReadMineAsync(later, w.Student)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, TermNotFound, later.GetAsync(TestApi.Url($"{Mine(w.Student)}?termId={second}")));
    }

    // ---- after the end

    [Fact]
    public async Task ACancelledIep_IsHidden_UntilASupervisorShowsIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Put, "guardian-view/cancelled", new { isShown = true }));
        await AssertRefusedAsync(HttpStatusCode.Conflict, OnlyCancelled, TryShowCancelledAsync(w.Huda, iep, true));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(guardian, "iep.to_read"));

        await ReadAsync(TryCancelIepAsync(w.Huda, iep, "STAFF-REASON"));
        await DrainOutboxAsync();
        Assert.Empty(IepsIn(await ReadMineAsync(guardian, w.Student)));
        JsonElement read = await OnlyIepAsync(w.Huda, w.Student);
        Assert.False(Is(read.GetProperty("guardianView"), "isCancelledShown"));
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "guardian-view/cancelled", new { }), "isShown");
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryShowCancelledAsync(w.Huda, iep, true, Version(iep)));

        read = await ReadAsync(TryShowCancelledAsync(w.Huda, iep, true));
        Assert.True(Is(read.GetProperty("guardianView"), "isCancelledShown"));
        Assert.False(Is(read, "canEdit"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("GuardianViewChanged", Text(line, "kind"));
        Assert.Equal([("cancelledShown", "false", "true")], ChangesOf(line));
        JsonElement page = await ReadMineAsync(guardian, w.Student);
        Assert.Equal("Cancelled", Text(Assert.Single(IepsIn(page)), "status"));
        Assert.DoesNotContain("STAFF-", page.GetRawText(), StringComparison.Ordinal);

        // The same again is no edit. Being shown is news, and being hidden is none.
        await ReadAsync(TryShowCancelledAsync(w.Layla, iep, true));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(guardian, "iep.to_read")).Length);
        await ReadAsync(TryShowCancelledAsync(w.Layla, iep, false));
        await DrainOutboxAsync();
        Assert.Empty(IepsIn(await ReadMineAsync(guardian, w.Student)));
        Assert.Equal(2, (await ToldAsync(guardian, "iep.to_read")).Length);
    }

    [Fact]
    public async Task ACancelledDraft_CannotBeShown()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryCancelIepAsync(w.Huda, iep));

        await AssertRefusedAsync(HttpStatusCode.Conflict, NeverActivated, TryShowCancelledAsync(w.Huda, iep, true));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NeverActivated, TryShowAsync(w.Huda, iep, "Services"));
        Assert.Empty(IepsIn(await ReadMineAsync(guardian, w.Student)));
    }

    [Fact]
    public async Task ACompletedIep_StaysVisible_AndItsPartsAreStillShownAndHidden()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await ReadAsync(TryCompleteAsync(w.Huda, iep));

        JsonElement mine = Assert.Single(IepsIn(await ReadMineAsync(guardian, w.Student)));
        Assert.Equal((FieldsWith(GoalsAndServices), "Completed"), (Fields(mine), Text(mine, "status")));

        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement"));
        Assert.Equal(FieldsWith("Placement"), Fields(Assert.Single(IepsIn(await ReadMineAsync(guardian, w.Student)))));

        // Nothing else of it changes.
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPutAsync(w.Huda, iep, "placement", new { kind = "ResourceRoom" }));
    }

    // ---- helpers

    private static string Mine(Guid student) => $"/api/v1/iep/my-children/{student}/ieps";

    private static Task<JsonElement> ReadMineAsync(HttpClient guardian, Guid student) => GetAsync(guardian, Mine(student));

    private static JsonElement[] IepsIn(JsonElement page) => [.. page.GetProperty("ieps").EnumerateArray()];

    /// <summary>The names of the terms, with a star at the current one.</summary>
    private static string TermsOf(JsonElement page) =>
        string.Join(' ', page.GetProperty("terms").EnumerateArray().Select(t => Text(t, "nameEn") + (Is(t, "isCurrent") ? "*" : string.Empty)));

    private static Task<HttpResponseMessage> TryShowAsync(HttpClient client, JsonElement iep, params string[] parts) =>
        TryPutAsync(client, iep, "guardian-view", new { guardianSees = parts });

    private static Task<HttpResponseMessage> TryShowCancelledAsync(HttpClient client, JsonElement iep, bool isShown, uint? version = null) =>
        TryPutAsync(client, iep, "guardian-view/cancelled", new { isShown }, version);

    private static string Fields(JsonElement element) => string.Join(' ', element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    /// <summary>The fields of an IEP that shows these parts.</summary>
    private static string FieldsWith(params string[] parts) =>
        string.Join(' ', Header.Split(' ').Concat(parts.Select(p => Parts[p]?.Field).OfType<string>()).Order(StringComparer.Ordinal));

    /// <summary>The name of every field at any depth, each once.</summary>
    private static string NamesWithin(JsonElement element) => string.Join(' ', Names(element).Distinct().Order(StringComparer.Ordinal));

    private static IEnumerable<string> Names(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => Names(p.Value).Prepend(p.Name)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Names),
        _ => [],
    };

    /// <summary>An Active IEP that has something in every part, and beside it what only the staff may read.</summary>
    private async Task<JsonElement> FullAsync(SectionWorld w)
    {
        await TwoObjectivesAsync(w);
        Guid strategy = await StrategyAsync(w, "PRAISE");
        (Guid speech, Guid social, Guid later) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "SOCIAL"), await ServiceAsync(w, "LATER"));
        (Guid time, Guid waiting, Guid math) = (await AccommodationAsync(w, "TIME"), await AccommodationAsync(w, "WAITING"), await SubjectAsync(w, "MATH"));
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId, outsideCentre: "مركز الأمل")));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(later, w.MohamedId)));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", new { accommodationId = time, forAllSubjects = false, subjectIds = new[] { math }, note = "10 دقائق" }));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", new { accommodationId = waiting, forAllSubjects = true }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "PartialInclusion", periodsPerWeek = 5, sharedActivities = "الرياضة" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "NextStage", expectedDate = InDays(150) }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "transition-plan/actions", new { description = "زيارة المدرسة", responsibleId = w.MohamedId, dueDate = InDays(90) }));

        // It brings the family role on the IEP, and with it what the catalog suggests for LOOKS.
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-role", new { contactHow = "رسالة", contactHowOften = "كل أسبوع", guidance = "القراءة قبل النوم" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", new
        {
            behaviour = "يصرخ", likelyReason = "Attention", strategyIds = new[] { strategy }, responsibleId = w.MohamedId, replacementBehaviour = "يرفع يده", whatToDo = "نمدح",
        }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/staff-note", new { text = "حساسية من الفول السوداني" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = "METHYL-TEST 5 mg" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم مبكرا" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "student-views", new { text = "أحب الرسم" }));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        return await ActivateAsync(w, iep);
    }
}
