using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 78: a Supervisor edits an IEP, its history shows it, and the care team is told.</summary>
public sealed class IepEditTests(ApiFactory factory) : IepTestBase(factory)
{
    private const string EditedKey = "iep.edited";
    private const string NotOpenIep = "iep.ieps.not_open";
    private const string IepSupervisorOnly = "iep.ieps.supervisor_only";

    [Theory]
    [InlineData("Draft")]
    [InlineData("Active")]
    public async Task EverySettingOfTheTemplate_CanBeChanged_AndIsMarkedAsChangedByHand(string status)
    {
        using SectionWorld w = await SectionWorldAsync();
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), status);

        JsonElement changed = await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => s["graceDays"] = 9)));
        Assert.Equal(["graceDays"], ChangedByHand(changed));

        changed = await ReadAsync(TryPutAsync(w.Layla, iep, "settings", new
        {
            settings = new
            {
                length = "Months", lengthMonths = 8, noticeDays = 20, graceDays = 5, behaviourPlan = "Shown", transitionPlan = "Required", familyRole = "Shown",
                consultation = "Required", sessionsWithoutImprovement = 11, daysWithoutSession = 12, followUpCheckDays = 13,
                masteryRule = new { sessions = 4, consecutive = false }, guardianSees = Seen,
            },
        }));

        JsonElement settings = changed.GetProperty("settings");
        Assert.Equal(("Months", 8, 20, 5), (Text(settings, "length"), settings.GetProperty("lengthMonths").GetInt32(),
            settings.GetProperty("noticeDays").GetInt32(), settings.GetProperty("graceDays").GetInt32()));
        Assert.Equal(("Shown", "Required", "Shown", "Required"),
            (Text(settings, "behaviourPlan"), Text(settings, "transitionPlan"), Text(settings, "familyRole"), Text(settings, "consultation")));
        Assert.Equal((11, 12, 13), (settings.GetProperty("sessionsWithoutImprovement").GetInt32(), settings.GetProperty("daysWithoutSession").GetInt32(),
            settings.GetProperty("followUpCheckDays").GetInt32()));
        Assert.Equal((4, false), MasteryOf(settings));
        Assert.Equal(["Services", "MedicalInformation"], Strings(settings, "guardianSees"));
        Assert.Equal(
            [
                "behaviourPlan", "consultation", "daysWithoutSession", "familyRole", "followUpCheckDays", "graceDays", "guardianSees", "length",
                "masteryRule", "noticeDays", "sessionsWithoutImprovement", "transitionPlan",
            ],
            ChangedByHand(changed).Order(StringComparer.Ordinal));

        // The default rule changes the objectives of a Draft only: on an Active IEP results are counted by theirs.
        Assert.Equal(status == "Draft" ? (4, false) : (3, true), MasteryOf(Assert.Single(ObjectivesOf(changed))));

        JsonElement[] history = await HistoryAsync(w.Mohamed, iep);
        Assert.Equal([("SettingsChanged", "layla"), ("SettingsChanged", "huda"), ("Created", "huda")],
            history.Select(h => (Text(h, "kind"), Text(h.GetProperty("by"), "fullName"))));
        AssertNow(history[0], "at");
        Assert.Equal([("graceDays", "7", "9")], ChangesOf(history[1]));
        Assert.Contains(("graceDays", "9", "5"), ChangesOf(history[0]));
        Assert.Contains(("lengthMonths", null, "8"), ChangesOf(history[0]));
    }

    [Fact]
    public async Task SettingsThatNoTemplateCouldHave_AreRefused()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);

        (string Field, Action<JsonObject> Change)[] wrong =
        [
            ("length", s => s["length"] = "Forever"),
            ("lengthMonths", s => s["lengthMonths"] = 5), // to the end of the academic year
            ("lengthMonths", s => s["length"] = "Months"),
            ("noticeDays", s => s["noticeDays"] = 366),
            ("graceDays", s => s.Remove("graceDays")),
            ("familyRole", s => s["familyRole"] = "Maybe"),
            ("sessionsWithoutImprovement", s => s["sessionsWithoutImprovement"] = 0),
            ("masteryRule.sessions", s => s["masteryRule"]!["sessions"] = 0),
            ("guardianSees", s => s["guardianSees"] = new JsonArray("Everything")),
        ];
        foreach ((string field, Action<JsonObject> change) in wrong)
        {
            await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, change)), $"settings.{field}");
        }

        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "settings", new { }), "settings");
        Assert.Equal(iep.GetRawText(), (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
    }

    [Fact]
    public async Task ThePresentLevelOfADomain_AndTheTwoNotes_CanBeEdited()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        JsonElement level = Assert.Single(iep.GetProperty("presentLevel").EnumerateArray());

        JsonElement edited = await ReadAsync(TryPutAsync(w.Huda, iep, $"present-levels/{Id(level)}",
            new { strengths = new { ar = " يحب الموسيقى والرسم. ", en = "Likes music and drawing." }, needs = new { ar = " ", en = (string?)null } }, Version(iep)));

        // Another version, although only a part of the IEP changed.
        Assert.NotEqual(Version(iep), Version(edited));
        level = Assert.Single(edited.GetProperty("presentLevel").EnumerateArray());
        Assert.Equal(("يحب الموسيقى والرسم.", "Likes music and drawing."), Both(level.GetProperty("strengths")));
        Assert.Equal((null, null), Both(level.GetProperty("needs")));

        edited = await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم المبكر" }));
        edited = await ReadAsync(TryPutAsync(w.Huda, edited, "student-views", new { text = "أحب الرياضيات" }));
        Assert.Equal(("النوم المبكر", "أحب الرياضيات"), (Text(edited, "familyPriorities"), Text(edited, "studentViews")));
        edited = await ReadAsync(TryPutAsync(w.Huda, iep, "student-views", new { text = "" }));
        Assert.True(IsNull(edited, "studentViews"));

        JsonElement[] history = await HistoryAsync(w.Huda, iep);
        Assert.Equal(["StudentViewsChanged", "StudentViewsChanged", "FamilyPrioritiesChanged", "PresentLevelChanged", "Created"], history.Select(h => Text(h, "kind")));
        Assert.Equal([("studentViews", "أحب الرياضيات", null)], ChangesOf(history[0]));
        Assert.Equal([("familyPriorities", null, "النوم المبكر")], ChangesOf(history[2]));
        Assert.Equal(["strengths", "needs"], ChangesOf(history[3]).Select(c => c.Field));
        Assert.All(history[3].GetProperty("changes").EnumerateArray(), c => Assert.Equal("Entry COM", Text(c.GetProperty("of"), "en")));

        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.present_levels.not_found",
            TryPutAsync(w.Huda, iep, $"present-levels/{Guid.CreateVersion7()}", new { strengths = new { }, needs = new { } }));
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, $"present-levels/{Id(level)}", new { }), "strengths", "needs");
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = new string('a', 2001) }), "text");
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranch_AndTheHeadSupervisor_EditAnIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", Teacher, Riyadh);
        using HttpClient admin = await AdminAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await DraftAsync(w);

        foreach (HttpClient reader in new[] { w.Mohamed, sara, coordinator, w.Ahmed })
        {
            await AssertNoneAsync(reader, iep, HttpStatusCode.Forbidden, IepSupervisorOnly);
        }

        foreach (HttpClient outsider in new[] { w.Omar, teacher, admin, guardian })
        {
            await AssertNoneAsync(outsider, iep, HttpStatusCode.NotFound, IepNotFound);
        }

        // Of a finished IEP they are told the same, and not its status.
        await SetStatusAsync(Id(iep), "Completed");
        await AssertNoneAsync(w.Mohamed, iep, HttpStatusCode.Forbidden, IepSupervisorOnly);
        await AssertNoneAsync(w.Omar, iep, HttpStatusCode.NotFound, IepNotFound);
        Assert.Single(await HistoryAsync(w.Huda, iep));
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    public async Task AnIepThatIsNoLongerOpen_RefusesEveryEdit(string status)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), status);

        foreach ((string part, object body) in Edits(iep))
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPutAsync(w.Huda, iep, part, body));
        }

        Assert.Single(await HistoryAsync(w.Huda, iep));
    }

    [Fact]
    public async Task AnEditOverAnOlderVersion_IsRefused_AlsoWhenTwoComeAtOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        string level = $"present-levels/{Id(Assert.Single(iep.GetProperty("presentLevel").EnumerateArray()))}";

        // Each waits for whoever has the IEPs of the student. The first changes only a part of the IEP.
        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryPutAsync(w.Huda, iep, level, new { strengths = new { ar = "أ", en = "a" }, needs = new { } }, Version(iep)),
            () => TryPutAsync(w.Layla, iep, "family-priorities", new { text = "ب" }, Version(iep)));

        JsonElement first = await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(answers[1]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryStartIepAsync(w.Layla, iep, Version(iep)));
        await ReadAsync(TryPutAsync(w.Layla, iep, "family-priorities", new { text = "ب" }, Version(first)));
        Assert.Equal(3, (await HistoryAsync(w.Huda, iep)).Length);
    }

    [Fact]
    public async Task EachEdit_TellsTheCareTeamInTheAppOnce_ButNotTheOneWhoActed()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        JsonElement iep = await DraftAsync(w);
        await JoinCareTeamAsync(w.World, "rami@masara.test");

        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم" }));
        await DrainOutboxAsync();

        foreach (HttpClient member in new[] { w.Mohamed, rami })
        {
            JsonElement told = Assert.Single(await ToldAsync(member, EditedKey));
            Assert.Equal(IepLink(iep), Text(told, "link"));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain("النوم", told.GetRawText(), StringComparison.Ordinal);
        }

        foreach (HttpClient other in new[] { w.Huda, w.Omar, w.Layla, w.Ahmed })
        {
            Assert.Empty(await ToldAsync(other, EditedKey));
        }

        // What changes nothing is no edit.
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = " النوم " }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, _ => { })));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(rami, EditedKey));
        Assert.Equal(2, (await HistoryAsync(w.Huda, iep)).Length);

        // Rami becomes a Supervisor too and stays on the care team.
        Assert.Equal(HttpStatusCode.Created,
            (await AssignAsync(w.Ahmed, await Factory.UserIdAsync("rami@masara.test"), await Factory.RoleIdAsync(Supervisor), Riyadh)).StatusCode);
        using HttpClient both = await Factory.SignInAsync("rami@masara.test", NewPassword, Riyadh);
        await ReadAsync(TryStartIepAsync(both, iep));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(both, EditedKey));
        Assert.Equal(2, (await ToldAsync(w.Mohamed, EditedKey)).Length);
    }

    private static readonly string[] Seen = ["MedicalInformation", "Services"];

    /// <summary>Each edit that a Draft and an Active IEP take, with a body that would do.</summary>
    private static (string Part, object Body)[] Edits(JsonElement iep) =>
    [
        ("age-range", new { ageRangeId = Guid.CreateVersion7() }),
        ("settings", SettingsWith(iep, s => s["graceDays"] = 9)),
        ($"present-levels/{Id(iep.GetProperty("presentLevel")[0])}", new { strengths = new { ar = "أ" }, needs = new { } }),
        ("family-priorities", new { text = "أ" }),
        ("student-views", new { text = "أ" }),
    ];

    private static async Task AssertNoneAsync(HttpClient client, JsonElement iep, HttpStatusCode status, string code)
    {
        foreach ((string part, object body) in Edits(iep).Append(("template", new { templateId = Guid.CreateVersion7() })))
        {
            await AssertRefusedAsync(status, code, TryPutAsync(client, iep, part, body));
        }

        await AssertRefusedAsync(status, code, TryStartIepAsync(client, iep));
        await AssertRefusedAsync(status, code, client.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/set-up")));
    }
}
