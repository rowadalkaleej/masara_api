using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 79: which objectives of the catalog are offered for an IEP, and picking one.</summary>
public sealed class IepObjectiveOfferTests(ApiFactory factory) : IepTestBase(factory)
{
    private const string NotOffered = "iep.objectives.not_offered";
    private const string NotForPoints = "iep.objectives.not_for_points";
    private const string AlreadyAdded = "iep.objectives.already_added";
    private const string HasObjective = "iep.points.has_objective";

    private static readonly string[] ThreePoints = ["Entry NAME", "Entry EYE", "Entry WORDS"];

    [Fact]
    public async Task APointWithSeveralLinkedObjectives_WaitsForAPick_AndOneWithoutAnyNeedsAnObjective()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid goal = await GoalAsync(w);
        Guid looks = await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        Guid watches = await ObjectiveAsync(w, "WATCHES", goal, [w.Entries.Eye]);
        JsonElement iep = await DraftAsync(w);

        Assert.Empty(ObjectivesOf(iep));
        Assert.Equal(["Objective", "Pick", "Objective"], ThreePoints.Select(p => Text(PointNamed(iep, p), "waitsFor")));
        JsonElement offer = await OfferAsync(w.Mohamed, iep, "Entry EYE");
        Assert.Equal(["LOOKS", "WATCHES"], CodesOf(offer));
        JsonElement first = offer.GetProperty("objectives")[0];
        Assert.Equal((looks, "COM", "Rating", 10m),
            (Id(first), Text(first.GetProperty("domain"), "code"), Text(first, "measurementType"), first.GetProperty("target").GetDecimal()));
        Assert.Equal(["ASD"], first.GetProperty("sourceDiagnoses").EnumerateArray().Select(d => Text(d, "code")));
        Assert.Equal(PointIds(iep, "Entry EYE"), first.GetProperty("pointIds").EnumerateArray().Select(p => p.GetGuid()));
        Assert.True(IsNull(first, "objectiveId"));

        // Mohamed is on the care team and signed the section.
        iep = await ReadAsync(TryAddObjectiveAsync(w.Mohamed, iep, watches, ["Entry EYE"], Version(iep)));
        JsonElement picked = Assert.Single(ObjectivesOf(iep));
        Assert.Equal(("Entry WATCHES", 6m, 10m, 2), (Text(picked.GetProperty("performance"), "en"), NumberOf(picked, "baseline"), NumberOf(picked, "target"),
            picked.GetProperty("priority").GetInt32()));
        Assert.Equal(["ASD"], picked.GetProperty("sourceDiagnoses").EnumerateArray().Select(d => Text(d, "code")));
        Assert.Equal((w.MohamedId, (3, true)), (Id(picked.GetProperty("responsible")), MasteryOf(picked)));
        Assert.Equal(["Entry EYE"], Points(picked));
        Assert.True(IsNull(PointNamed(iep, "Entry EYE"), "waitsFor"));

        // A point that has an objective gets no second one.
        await AssertRefusedAsync(HttpStatusCode.Conflict, HasObjective, w.Huda.GetAsync(TestApi.Url(OfferUrl(iep, "Entry EYE"))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, HasObjective, TryAddObjectiveAsync(w.Huda, iep, looks, ["Entry EYE"]));

        // Somebody links one in the catalog.
        await ObjectiveAsync(w, "CALLS", goal, [w.Entries.Name]);
        Assert.Equal("Pick", Text(PointNamed(await OnlyIepAsync(w.Huda, w.Student), "Entry NAME"), "waitsFor"));

        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("ObjectiveAdded", w.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("objective", null, "Entry WATCHES"), ("points", null, "Entry EYE")], ChangesOf(line));
    }

    [Fact]
    public async Task OnlyWhatTheStandardSetAndTheDiagnosesLink_IsOffered_EachOnce_AndNothingElseCanBePicked()
    {
        using SectionWorld w = await SectionWorldAsync();

        // Of the category that the educational diagnosis is approved with, which no medical diagnosis of Salem is in.
        Guid hears = await EntryAsync(w, "skill-items", "HEARS", w.Entries.SkillArea, new { type = "Rating", discipline = w.Entries.Psychology });
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-categories/{w.World.Catalog.Sensory}/links/{hears}", null, HttpStatusCode.OK);
        Submitted s = await SubmitAsync(w);
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Sensory, [
            Propose(s.Name, "AddToIep", 1), Propose(s.Eye, "AddToIep", 2), Propose(s.Words, "AddToIep", 3)])));
        await DrainOutboxAsync();
        JsonElement iep = await OnlyIepAsync(w.Huda, w.Student);
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "A-FOCUS", goal, [w.Entries.Focus]);
        await ObjectiveAsync(w, "B-BOTH", goal, [w.Entries.Eye, w.Entries.Words]);
        await ObjectiveAsync(w, "C-HEARS", goal, [hears]);
        Guid hidden = await ObjectiveAsync(w, "D-HIDDEN", goal, [w.Entries.Hidden]);

        JsonElement offer = await OfferAsync(w.Huda, iep);

        // Those with a source diagnosis first.
        Assert.Equal(["B-BOTH", "C-HEARS", "A-FOCUS"], CodesOf(offer));
        Assert.Equal([["ASD"], ["SENS"], []], offer.GetProperty("objectives").EnumerateArray()
            .Select(o => o.GetProperty("sourceDiagnoses").EnumerateArray().Select(d => Text(d, "code")!).ToArray()));
        Assert.Equal(0, offer.GetProperty("otherAgesCount").GetInt32());
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOffered, TryAddObjectiveAsync(w.Huda, iep, hidden, []));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOffered, TryAddObjectiveAsync(w.Huda, iep, hidden, ["Entry EYE"]));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOffered, TryAddObjectiveAsync(w.Huda, iep, Guid.CreateVersion7(), []));

        // Nor when it is of another age.
        Guid later = await AgeRangeAsync(w, "LATER", 600, 1200);
        await EditEntryAsync(w, $"{Catalog}/objectives/{hidden}", ageRanges: [later]);
        Assert.Equal(0, (await OfferAsync(w.Huda, iep)).GetProperty("otherAgesCount").GetInt32());
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOffered, TryAddObjectiveAsync(w.Huda, iep, hidden, []));
        Assert.Single(await HistoryAsync(w.Huda, iep));
    }

    [Fact]
    public async Task TheOffer_IsNarrowedToTheAgeRange_AndTheOthersAreCountedAndCanBePicked()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid now = await AgeRangeAsync(w, "NOW", 0, 600);
        Guid later = await AgeRangeAsync(w, "LATER", 600, 1200);
        JsonElement iep = await DraftAsync(w);
        await AgedObjectivesAsync(w, now, later);

        foreach (string[] points in new string[][] { [], ["Entry EYE"] })
        {
            JsonElement offer = await OfferAsync(w.Mohamed, iep, points);
            Assert.Equal(["ANY", "NOWS"], CodesOf(offer));
            Assert.Equal((1, "LATERS"), (offer.GetProperty("otherAgesCount").GetInt32(), Assert.Single(CodesOf(offer, "otherAges"))));
            Assert.Empty(offer.GetProperty("objectives")[0].GetProperty("ageRanges").EnumerateArray());
            Assert.Equal(["LATER"], offer.GetProperty("otherAges")[0].GetProperty("ageRanges").EnumerateArray().Select(r => Text(r, "code")));
        }

        JsonElement other = (await OfferAsync(w.Mohamed, iep)).GetProperty("otherAges")[0];
        iep = await ReadAsync(TryAddObjectiveAsync(w.Mohamed, iep, Id(other), ["Entry EYE"]));
        Assert.Equal("Entry LATERS", Text(Assert.Single(ObjectivesOf(iep)).GetProperty("performance"), "en"));
    }

    [Fact]
    public async Task OnAnIepWithoutAnAgeRange_OnlyThoseOfAllAgesAreInTheList()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Assert.True(IsNull(iep, "ageRange"));
        await AgedObjectivesAsync(w, await AgeRangeAsync(w, "NOW", 0, 600), await AgeRangeAsync(w, "LATER", 600, 1200));

        JsonElement offer = await OfferAsync(w.Huda, iep, "Entry EYE");

        Assert.Equal(["ANY"], CodesOf(offer));
        Assert.Equal(["LATERS", "NOWS"], CodesOf(offer, "otherAges"));
    }

    [Fact]
    public async Task SeveralPoints_GetOneObjectiveThatIsLinkedToEachOfThem_AndTheIepHasItOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Guid goal = await GoalAsync(w);
        Guid looks = await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        Guid answers = await ObjectiveAsync(w, "ANSWERS", goal, [w.Entries.Eye, w.Entries.Name], a =>
        {
            a["measurementType"] = "PercentCorrect";
            a["target"] = 80;
        });

        Assert.Equal(["ANSWERS"], CodesOf(await OfferAsync(w.Huda, iep, "Entry EYE", "Entry NAME")));
        Assert.Empty(CodesOf(await OfferAsync(w.Huda, iep, "Entry EYE", "Entry WORDS")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotForPoints, TryAddObjectiveAsync(w.Huda, iep, answers, ["Entry EYE", "Entry WORDS"]));

        iep = await ReadAsync(TryAddObjectiveAsync(w.Huda, iep, answers, ["Entry EYE", "Entry NAME"]));
        JsonElement picked = Assert.Single(ObjectivesOf(iep));
        Assert.Equal(["Entry NAME", "Entry EYE"], Points(picked));

        // No is 0 and 6 of 10 is 60.
        Assert.Equal((30m, 80m, 1, 5m), (NumberOf(picked, "baseline"), NumberOf(picked, "target"), picked.GetProperty("priority").GetInt32(), NumberOf(picked, "minimumAttempts")));
        Assert.True(IsNull(picked, "trials"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, TryAddObjectiveAsync(w.Huda, iep, answers, []));

        // The offer shows where it is, and leaves out what is only for points that have an objective.
        JsonElement offered = Assert.Single((await OfferAsync(w.Huda, iep)).GetProperty("objectives").EnumerateArray());
        Assert.Equal(("ANSWERS", Id(picked)), (Text(offered, "code"), offered.GetProperty("objectiveId").GetGuid()));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.points.not_found",
            SendVersionedAsync(w.Huda, HttpMethod.Post, $"{IepUrl(Id(iep))}/objectives", new { objectiveId = looks, pointIds = new[] { Guid.CreateVersion7() } }, null));
    }

    [Fact]
    public async Task YesOrNoPoints_GiveTheShareAnsweredYes_AndNobodyIsResponsibleWhenTheAuthorIsNotOnTheCareTeam()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid waves = await StandardItemAsync(w, "WAVES", w.Entries.SkillArea, "YesNo");
        Guid nods = await StandardItemAsync(w, "NODS", w.Entries.SkillArea, "YesNo");
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        (Guid name, Guid wave, Guid nod) = (Id(ItemOf(section, w.Entries.Name)), Id(ItemOf(section, waves)), Id(ItemOf(section, nods)));
        await ReadAsync(TrySaveAsync(w.Huda, Id(section), [YesNo(name, "No"), YesNo(wave, "Yes"), YesNo(nod, "No")]));
        object[] decisions = [Propose(name, "AddToIep", 1), Propose(wave, "AddToIep"), Propose(nod, "AddToIep", 2)];
        await ReadAsync(TrySignWithAsync(w.Huda, Id(section), decisions));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, decisions)));
        await DrainOutboxAsync();
        JsonElement iep = await OnlyIepAsync(w.Huda, w.Student);
        Guid greets = await ObjectiveAsync(w, "GREETS", await GoalAsync(w), [w.Entries.Name, waves, nods], a =>
        {
            a["measurementType"] = "PercentCorrect";
            a["target"] = 90;
        });

        iep = await ReadAsync(TryAddObjectiveAsync(w.Huda, iep, greets, ["Entry NAME", "Entry WAVES", "Entry NODS"]));

        JsonElement picked = Assert.Single(ObjectivesOf(iep));
        Assert.Equal(33.33m, NumberOf(picked, "baseline"));
        Assert.True(IsNull(picked, "responsible"));
        Assert.Empty(Uncovered(iep));
    }

    [Fact]
    public async Task ThePickedObjective_GivesAnAcademicPointItsSubject()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid arabic = await SubjectAsync(w, "ARB");
        Guid maths = await SubjectAsync(w, "MTH");
        Guid academic = await EntryAsync(w, "domains", "ACD");
        Guid area = await EntryAsync(w, "skill-areas", "WRITING", academic);
        Guid spells = await StandardItemAsync(w, "SPELLS", area);
        await ObjectiveAsync(w, "SPELL-A", await EntryAsync(w, "goals", "ARABIC", academic, new { subject = arabic }), [spells]);
        Guid inMaths = await ObjectiveAsync(w, "SPELL-B", await EntryAsync(w, "goals", "MATHS", academic, new { subject = maths }), [spells]);
        JsonElement iep = await DraftWithRatingsAsync(w, (spells, 4));
        Assert.True(IsNull(Assert.Single(Services(iep, "academicServices")), "subject"));
        Assert.Equal(["ARB", "MTH"], (await OfferAsync(w.Huda, iep, "Entry SPELLS")).GetProperty("objectives").EnumerateArray()
            .Select(o => Text(o.GetProperty("subject"), "code")));

        iep = await ReadAsync(TryAddObjectiveAsync(w.Huda, iep, inMaths, ["Entry SPELLS"]));

        // The goal without a subject is gone with its only point.
        JsonElement service = Assert.Single(Services(iep, "academicServices"));
        Assert.Equal("MTH", Text(service.GetProperty("subject"), "code"));
        Assert.Equal(["Entry SPELLS"], Points(Assert.Single(service.GetProperty("objectives").EnumerateArray())));
    }

    [Fact]
    public async Task AnObjectiveOfADomainWithoutPoints_BringsItsGoal_AndASupervisorAddsThePresentLevel()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Guid play = await EntryAsync(w, "domains", "PLAY");
        Guid shares = await ObjectiveAsync(w, "SHARES", await EntryAsync(w, "goals", "TOGETHER", play), [w.Entries.Focus]);
        Guid looks = await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);

        // One that is linked to a point is picked for that point.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.objectives.points_needed", TryAddObjectiveAsync(w.Huda, iep, looks, []));
        iep = await ReadAsync(TryAddObjectiveAsync(w.Mohamed, iep, shares, []));

        JsonElement service = Services(iep).Single(s => Text(s.GetProperty("domain"), "code") == "PLAY");
        JsonElement added = Assert.Single(service.GetProperty("objectives").EnumerateArray());
        Assert.Empty(Points(added));
        Assert.True(IsNull(added, "baseline") && IsNull(added, "priority"));

        // Nobody signed a point for it, so it is for the one who added it.
        Assert.Equal(w.MohamedId, Id(added.GetProperty("responsible")));

        object level = new { domainId = play, strengths = new { ar = "يحب اللعب.", en = "Likes to play." }, needs = new { } };
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.ieps.supervisor_only", TryAddLevelAsync(w.Mohamed, iep, level));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryAddLevelAsync(w.Omar, iep, level));
        await AssertInvalidAsync(TryAddLevelAsync(w.Huda, iep, new { strengths = new { ar = " " }, needs = new { } }), "domainId", "strengths");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.present_levels.domain_not_offered",
            TryAddLevelAsync(w.Huda, iep, new { domainId = looks, strengths = new { ar = "أ" }, needs = new { } }));
        iep = await ReadAsync(TryAddLevelAsync(w.Huda, iep, level));
        Assert.Equal(["COM", "PLAY"], iep.GetProperty("presentLevel").EnumerateArray().Select(l => Text(l.GetProperty("domain"), "code")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.present_levels.already_added", TryAddLevelAsync(w.Huda, iep, level));

        JsonElement[] history = await HistoryAsync(w.Huda, iep);
        Assert.Equal(["PresentLevelAdded", "ObjectiveAdded", "Created"], history.Select(h => Text(h, "kind")));
        Assert.Equal([("strengths", null, "Likes to play.")], ChangesOf(history[0]));
        Assert.Equal([("objective", null, "Entry SHARES")], ChangesOf(history[1]));
    }

    [Fact]
    public async Task WhoOnlyReadsTheIep_IsOfferedNothing_AndForEveryoneElseItDoesNotExist()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", Teacher, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await DraftAsync(w);
        Guid looks = await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);

        foreach (HttpClient reader in new[] { sara, coordinator, w.Ahmed })
        {
            Assert.False(Is(await OnlyIepAsync(reader, w.Student), "canAddObjective"));
            await AssertNoneAsync(reader, HttpStatusCode.Forbidden, "iep.ieps.supervisor_only");
        }

        foreach (HttpClient outsider in new[] { w.Omar, teacher, guardian })
        {
            await AssertNoneAsync(outsider, HttpStatusCode.NotFound, IepNotFound);
        }

        foreach (HttpClient staff in new[] { w.Huda, w.Layla, w.Mohamed })
        {
            Assert.True(Is(await OnlyIepAsync(staff, w.Student), "canAddObjective"));
            Assert.Equal(["LOOKS"], CodesOf(await OfferAsync(staff, iep)));
        }

        await SetStatusAsync(Id(iep), "Completed");
        Assert.False(Is(await OnlyIepAsync(w.Mohamed, w.Student), "canAddObjective"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryAddObjectiveAsync(w.Mohamed, iep, looks, ["Entry EYE"]));

        async Task AssertNoneAsync(HttpClient client, HttpStatusCode status, string code)
        {
            await AssertRefusedAsync(status, code, client.GetAsync(TestApi.Url(OfferUrl(iep))));
            await AssertRefusedAsync(status, code, TryAddObjectiveAsync(client, iep, looks, ["Entry EYE"]));
        }
    }

    [Fact]
    public async Task TwoWhoPickAtOnce_PutOneObjectiveOnTheIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Guid goal = await GoalAsync(w);
        Guid looks = await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        Guid watches = await ObjectiveAsync(w, "WATCHES", goal, [w.Entries.Eye]);

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryAddObjectiveAsync(w.Mohamed, iep, looks, ["Entry EYE"]),
            () => TryAddObjectiveAsync(w.Huda, iep, looks, ["Entry EYE"]),
            () => TryAddObjectiveAsync(w.Layla, iep, watches, ["Entry EYE"]));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, Task.FromResult(answers[1]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, HasObjective, Task.FromResult(answers[2]));
        Assert.Equal("Entry LOOKS", Text(Assert.Single(ObjectivesOf(await OnlyIepAsync(w.Huda, w.Student))).GetProperty("performance"), "en"));
    }

    /// <summary>Three objectives for EYE: ANY for all ages, NOWS and LATERS for one Age range each.</summary>
    private static async Task AgedObjectivesAsync(SectionWorld w, Guid now, Guid later)
    {
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "ANY", goal, [w.Entries.Eye]);
        await EditEntryAsync(w, $"{Catalog}/objectives/{await ObjectiveAsync(w, "NOWS", goal, [w.Entries.Eye])}", ageRanges: [now]);
        await EditEntryAsync(w, $"{Catalog}/objectives/{await ObjectiveAsync(w, "LATERS", goal, [w.Entries.Eye])}", ageRanges: [later]);
    }

    private static Task<HttpResponseMessage> TryAddLevelAsync(HttpClient client, JsonElement iep, object body) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/present-levels", body, null);
}
