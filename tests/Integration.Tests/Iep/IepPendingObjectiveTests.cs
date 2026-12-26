using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 79: a goal or an objective in own words, the decision of a Supervisor, and what its author can do after a
/// rejection.</summary>
public sealed class IepPendingObjectiveTests(ApiFactory factory) : IepTestBase(factory)
{
    private const string SentKey = "iep.pending_objective_sent";
    private const string RejectedKey = "iep.pending_objective_rejected";
    private const string Mine = "/api/v1/iep/pending-objectives/mine";
    private const string NotWaiting = "iep.objectives.not_waiting";
    private const string NotPending = "iep.objectives.not_pending";
    private const string NotYoursObjective = "iep.objectives.not_yours";
    private const string IepSupervisorOnly = "iep.ieps.supervisor_only";

    [Fact]
    public async Task ACareTeamMemberWritesAnObjectiveForSeveralPoints_AndItIsPending_AndCoversThem()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Assert.Equal("Objective", Text(PointNamed(iep, "Entry EYE"), "waitsFor"));

        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE", "Entry NAME"]));

        JsonElement own = Own(iep);
        Assert.Equal(("يروي قصة", "Tells a story"), Both(own.GetProperty("performance")));
        Assert.Equal(("أمام زملائه", "In front of classmates"), Both(own.GetProperty("condition")));
        Assert.Equal(("في ٣ من ٤ محاولات", "In 3 of 4 tries"), Both(own.GetProperty("criterion")));
        Assert.Equal((true, "Waiting", w.MohamedId), (Is(own, "isPending"), StateOf(own), Id(own.GetProperty("ownText").GetProperty("author"))));
        Assert.True(IsNull(own, "status") && IsNull(own, "catalogObjectiveId") && IsNull(own.GetProperty("ownText"), "decidedBy"));

        // NAME is a "no" and EYE a 6. Mohamed signed their section.
        Assert.Equal(("Rating", 3m, 10m, 1), (Text(own, "measurementType"), NumberOf(own, "baseline"), NumberOf(own, "target"), own.GetProperty("priority").GetInt32()));
        Assert.Equal(((3, true), w.MohamedId), (MasteryOf(own), Id(own.GetProperty("responsible"))));
        Assert.Equal(["Entry NAME", "Entry EYE"], Points(own));
        Assert.Equal(["Entry WORDS"], Uncovered(iep));
        Assert.True(IsNull(PointNamed(iep, "Entry EYE"), "waitsFor"));

        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("PendingObjectiveWritten", w.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("objective", null, "Tells a story"), ("points", null, "Entry NAME\nEntry EYE")], ChangesOf(line));

        // It has no status on an Active IEP either, and is not stopped.
        await SetStatusAsync(Id(iep), "Active");
        own = Own(await OnlyIepAsync(w.Huda, w.Student));
        Assert.True(IsNull(own, "status"));
        Assert.False(Is(own, "canStop"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.pending", TryStopAsync(w.Huda, iep, own));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.points.has_objective", TryWriteAsync(w.Huda, iep, ["Entry EYE"]));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.points.not_found",
            TryWriteForAsync(w.Huda, iep, new { wording = Words(), pointIds = new[] { Guid.CreateVersion7() } }));
    }

    [Fact]
    public async Task TheSupervisorsOfTheBranchAreTold_ButNotTheAuthor()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await DraftAsync(w);

        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await DrainOutboxAsync();

        foreach (HttpClient supervisor in new[] { w.Huda, reem })
        {
            JsonElement told = Assert.Single(await ToldAsync(supervisor, SentKey));
            Assert.Equal(IepLink(iep), Text(told, "link"));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain("Tells a story", told.GetRawText(), StringComparison.Ordinal);
        }

        // A Supervisor writes one too, and the other one is told.
        await ReadAsync(TryWriteAsync(w.Huda, iep, ["Entry NAME"], Words(new { en = "Says a name" })));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Huda, SentKey));
        Assert.Equal(2, (await ToldAsync(reem, SentKey)).Length);
        Assert.NotEmpty(await ToldAsync(w.Mohamed, "iep.edited"));
        foreach (HttpClient other in new[] { w.Mohamed, w.Omar, w.Layla })
        {
            Assert.Empty(await ToldAsync(other, SentKey));
        }
    }

    [Fact]
    public async Task OneForADomain_StandsUnderItsGoal_WithASubjectOnlyWhenItIsAcademic()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Guid academic = await EntryAsync(w, "domains", "ACD");
        Guid motor = await EntryAsync(w, "domains", "MOT");
        Guid maths = await SubjectAsync(w, "MATHS");

        iep = await ReadAsync(WriteAsync(motor));
        JsonElement goal = Services(iep).Single(g => Text(g.GetProperty("domain"), "code") == "MOT");
        JsonElement own = Assert.Single(goal.GetProperty("objectives").EnumerateArray());
        Assert.Equal((true, w.MohamedId), (Is(own, "isPending"), Id(own.GetProperty("responsible"))));
        Assert.Empty(Points(own));
        Assert.True(IsNull(own, "baseline"));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.goals.subject_needed", WriteAsync(academic));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.goals.subject_not_offered", WriteAsync(academic, motor));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.goals.subject_not_offered", WriteAsync(motor, maths));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.goals.domain_not_offered", WriteAsync(w.Entries.Eye));
        iep = await ReadAsync(WriteAsync(academic, maths));
        Assert.Equal("MATHS", Text(Assert.Single(Services(iep, "academicServices")).GetProperty("subject"), "code"));

        // The catalog links an objective to a skill item, and this one has none: it stays on this IEP.
        await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, own));
        await DrainOutboxAsync();
        Assert.Empty(await ItemsAsync(w.Layla, $"{Catalog}/own-text"));

        Task<HttpResponseMessage> WriteAsync(Guid domain, Guid? subject = null) =>
            TryWriteForAsync(w.Mohamed, iep, new { wording = Words(), pointIds = Array.Empty<Guid>(), domainId = domain, subjectId = subject });
    }

    [Fact]
    public async Task EachTextIsWritten_InOneLanguageAtLeast_WithinTheLimitsOfTheCatalog()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Guid[] pointIds = PointIds(iep, "Entry EYE");
        Guid domainId = await DomainAsync(w);

        await AssertInvalidAsync(TryWriteForAsync(w.Mohamed, iep, new { }), "wording", "pointIds");
        await AssertInvalidAsync(TryWriteForAsync(w.Mohamed, iep, new { wording = new { }, pointIds }), "wording.performance", "wording.condition", "wording.criterion");
        await AssertInvalidAsync(TryWriteForAsync(w.Mohamed, iep, new { wording = Words(new { ar = " " }), pointIds }), "wording.performance");
        await AssertInvalidAsync(TryWriteForAsync(w.Mohamed, iep, new { wording = Words(new { en = new string('a', 201) }), pointIds }), "wording.performance.en");
        await AssertInvalidAsync(TryWriteForAsync(w.Mohamed, iep, new { wording = Words(criterion: new { ar = new string('ا', 2001) }), pointIds }), "wording.criterion.ar");
        await AssertInvalidAsync(TryWriteForAsync(w.Mohamed, iep, new { wording = Words(), pointIds = Array.Empty<Guid>() }), "domainId");
        await AssertInvalidAsync(TryWriteForAsync(w.Mohamed, iep, new { wording = Words(), pointIds, domainId }), "domainId");
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryWriteForAsync(w.Mohamed, iep, new { wording = Words(), pointIds }, Version(iep) + 1));

        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"], Words(new { en = " Tells a story " })));
        Assert.Equal((null, "Tells a story"), Both(Own(iep).GetProperty("performance")));
    }

    [Fact]
    public async Task OnlyASupervisorDecides_AndWhoOnlyReadsWritesNothing()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement iep = await DraftAsync(w);

        // Rami writes it for a point that Mohamed assessed, so Mohamed is responsible for it.
        iep = await ReadAsync(TryWriteAsync(rami, iep, ["Entry EYE"]));
        JsonElement own = Own(iep);
        Assert.Equal(w.MohamedId, Id(own.GetProperty("responsible")));
        Assert.Equal((true, true, true, false), await MayAsync(rami));
        Assert.Equal((true, true, true, false), await MayAsync(w.Mohamed));
        Assert.Equal((true, true, true, true), await MayAsync(w.Huda));
        foreach (HttpClient reader in new[] { sara, coordinator, w.Ahmed })
        {
            Assert.Equal((false, false, false, false), await MayAsync(reader));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryWriteAsync(reader, iep, ["Entry NAME"]));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryRewordAsync(reader, iep, own));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryRemoveAsync(reader, iep, own));
        }

        foreach (HttpClient refused in new[] { rami, w.Mohamed, sara, coordinator, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryApproveObjectiveAsync(refused, iep, own));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryRejectObjectiveAsync(refused, iep, own));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryWriteAsync(w.Omar, iep, ["Entry NAME"]));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryApproveObjectiveAsync(w.Omar, iep, own));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryRejectObjectiveAsync(w.Omar, iep, own));

        // Its values are changed as those of every objective, also for a point that nothing in the catalog links to it.
        iep = await ReadAsync(TryEditObjectiveAsync(rami, iep, own, v => v["pointIds"] = JsonSerializer.SerializeToNode(PointIds(iep, "Entry EYE", "Entry NAME"))));
        Assert.Equal(["Entry NAME", "Entry EYE"], Points(Own(iep)));

        // Once it is approved it is an objective like the others: Rami is not responsible for it.
        iep = await ReadAsync(TryApproveObjectiveAsync(w.Layla, iep, own));
        own = Own(iep);
        Assert.Equal((false, "Approved", await Factory.UserIdAsync("layla@masara.test")),
            (Is(own, "isPending"), StateOf(own), Id(own.GetProperty("ownText").GetProperty("decidedBy"))));
        Assert.Equal((false, false, false, false), await MayAsync(rami));
        Assert.Equal((true, false, true, false), await MayAsync(w.Mohamed));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYoursObjective, TryRewordAsync(rami, iep, own));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPending, TryRewordAsync(w.Mohamed, iep, own));
        await SetStatusAsync(Id(iep), "Active");
        Assert.Equal("NotStarted", Text(Own(await OnlyIepAsync(w.Huda, w.Student)), "status"));

        async Task<(bool Edit, bool Wording, bool Remove, bool Decide)> MayAsync(HttpClient client)
        {
            JsonElement o = Own(await OnlyIepAsync(client, w.Student));
            return (Is(o, "canEdit"), Is(o, "canEditWording"), Is(o, "canRemove"), Is(o, "canDecide"));
        }
    }

    [Fact]
    public async Task TheAuthorIsToldOfARejection_FindsItOnTheHomePage_AndSendsItAgain()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Huda, SentKey));
        Assert.Empty(await ListAsync(w.Mohamed, Mine));
        await AssertInvalidAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep), " "), "reason");
        await AssertInvalidAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep), null), "reason");

        iep = await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep), " الهدف واسع جدا. "));

        JsonElement own = Own(iep);
        Assert.Equal((true, "Rejected", "الهدف واسع جدا."), (Is(own, "isPending"), StateOf(own), Text(own.GetProperty("ownText"), "rejectReason")));
        Assert.False(Is(own, "canDecide"));
        Assert.Equal(["Entry EYE"], Points(own));
        Assert.Equal([("ownText", "Waiting", "Rejected"), ("reason", null, "الهدف واسع جدا.")], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotWaiting, TryApproveObjectiveAsync(w.Huda, iep, own));
        await DrainOutboxAsync();
        JsonElement told = Assert.Single(await ToldAsync(w.Mohamed, RejectedKey));
        Assert.Equal(IepLink(iep), Text(told, "link"));
        Assert.Contains("الهدف واسع جدا.", Text(told, "bodyAr"), StringComparison.Ordinal);
        Assert.Contains("الهدف واسع جدا.", Text(told, "bodyEn"), StringComparison.Ordinal);
        Assert.Empty(await ToldAsync(w.Huda, RejectedKey));

        JsonElement mine = Assert.Single(await ListAsync(w.Mohamed, Mine));
        Assert.Equal((Id(own), Id(iep), "Rejected", "الهدف واسع جدا."),
            (mine.GetProperty("objectiveId").GetGuid(), mine.GetProperty("iepId").GetGuid(), Text(mine, "state"), Text(mine, "rejectReason")));
        Assert.Equal((w.Student, "Tells a story"), (Id(mine.GetProperty("student")), Text(mine.GetProperty("performance"), "en")));
        Assert.Empty(await ListAsync(w.Huda, Mine));

        iep = await ReadAsync(TryRewordAsync(w.Mohamed, iep, own, Words(new { ar = "يروي قصة قصيرة", en = "Tells a short story" })));

        own = Own(iep, "Tells a short story");
        Assert.Equal("Waiting", StateOf(own));
        Assert.True(IsNull(own.GetProperty("ownText"), "rejectReason") && IsNull(own.GetProperty("ownText"), "decidedBy"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("PendingObjectiveChanged", Text(line, "kind"));
        Assert.Equal([("ownText", "Rejected", "Waiting"), ("performance", "Tells a story", "Tells a short story")], ChangesOf(line));
        Assert.Empty(await ListAsync(w.Mohamed, Mine));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(w.Huda, SentKey)).Length);

        // While it waits, another wording is an edit that does not ask again, and the same wording is none.
        uint version = Version(iep);
        Assert.Equal(version, Version(await ReadAsync(TryRewordAsync(w.Mohamed, iep, own, Words(new { ar = "يروي قصة قصيرة", en = "Tells a short story" })))));
        iep = await ReadAsync(TryRewordAsync(w.Mohamed, iep, own));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(w.Huda, SentKey)).Length);

        // Rejected again, it can be sent with the same wording: another value was changed.
        iep = await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, own));
        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, Own(iep), v => v["target"] = 7));
        Assert.Equal("Rejected", StateOf(Own(iep)));
        iep = await ReadAsync(TryRewordAsync(w.Mohamed, iep, own));
        Assert.Equal("Waiting", StateOf(Own(iep)));

        // The version that the Supervisor read is no longer the one to approve.
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveObjectiveAsync(w.Huda, iep, own, version));
        Assert.Equal("Approved", StateOf(Own(await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, own, Version(iep))))));
    }

    [Fact]
    public async Task TheAuthorWithdrawsIt_AlsoOnAnActiveIep_AndItsPointWaitsAgain()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        iep = await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep)));
        Assert.True(Is(Own(await OnlyIepAsync(w.Mohamed, w.Student)), "canRemove"));

        iep = await ReadAsync(TryRemoveAsync(w.Mohamed, iep, Own(iep)));

        Assert.Empty(ObjectivesOf(iep));
        Assert.Equal("Objective", Text(PointNamed(iep, "Entry EYE"), "waitsFor"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("ObjectiveRemoved", Text(line, "kind"));
        Assert.Equal([("objective", "Tells a story", null), ("points", "Entry EYE", null)], ChangesOf(line));
        Assert.Empty(await ListAsync(w.Mohamed, Mine));
        await DrainOutboxAsync();

        // Withdrawn before anybody was told.
        Assert.Empty(await ToldAsync(w.Mohamed, RejectedKey));
        Assert.Empty(await ToldAsync(w.Huda, SentKey));
    }

    [Fact]
    public async Task AnAuthorWhoLeftTheCareTeam_IsNotTold_AndASupervisorGoesOnWithIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"], Words(new { en = "Says a name" })));
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        iep = await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep)));
        iep = await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep, "Says a name")));
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(w.Mohamed, RejectedKey));
        Assert.Empty(await ListAsync(w.Mohamed, Mine));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryRewordAsync(w.Mohamed, iep, Own(iep)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryRemoveAsync(w.Mohamed, iep, Own(iep)));

        // Huda sends one again and approves it, and takes the other one off.
        iep = await ReadAsync(TryRewordAsync(w.Huda, iep, Own(iep)));
        iep = await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep)));
        Assert.Equal(("Approved", w.MohamedId), (StateOf(Own(iep)), Id(Own(iep).GetProperty("ownText").GetProperty("author"))));

        // Back on the care team, the author finds the other one.
        await AddMemberAsync(w.Huda, w.Student, w.MohamedId);
        Assert.Equal("Says a name", Text(Assert.Single(await ListAsync(w.Mohamed, Mine)).GetProperty("performance"), "en"));
        iep = await ReadAsync(TryRemoveAsync(w.Huda, iep, Own(iep, "Says a name")));
        Assert.Equal(["Entry NAME", "Entry WORDS"], Uncovered(iep));
        Assert.Empty(await ListAsync(w.Mohamed, Mine));
    }

    [Fact]
    public async Task OnAnIepThatIsNoLongerOpen_NothingIsWrittenOrDecided_AndNothingWaitsForTheAuthor()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"], Words(new { en = "Says a name" })));
        iep = await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep, "Says a name")));
        JsonElement own = Own(iep);
        Assert.Single(await ListAsync(w.Mohamed, Mine));

        foreach (string status in new[] { "Completed", "Cancelled" })
        {
            await SetStatusAsync(Id(iep), status);
            Assert.Empty(await ListAsync(w.Mohamed, Mine));
            foreach (Task<HttpResponseMessage> refused in new[]
            {
                TryWriteAsync(w.Mohamed, iep, ["Entry WORDS"]), TryRewordAsync(w.Mohamed, iep, own), TryApproveObjectiveAsync(w.Huda, iep, own),
                TryRejectObjectiveAsync(w.Huda, iep, own), TryRemoveAsync(w.Mohamed, iep, own),
            })
            {
                await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", refused);
            }

            own = Own(await OnlyIepAsync(w.Huda, w.Student));
            Assert.False(Is(own, "canEditWording") || Is(own, "canDecide") || Is(own, "canRemove"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OfTwoSupervisorsWhoDecideAtOnce_TheFirstCounts(bool approvalFirst)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        JsonElement own = Own(iep);
        Func<Task<HttpResponseMessage>> approve = () => TryApproveObjectiveAsync(w.Huda, iep, own);
        Func<Task<HttpResponseMessage>> reject = () => TryRejectObjectiveAsync(w.Layla, iep, own);

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            approvalFirst ? approve : reject, approvalFirst ? reject : approve, approve);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotWaiting, Task.FromResult(answers[1]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotWaiting, Task.FromResult(answers[2]));
        iep = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal(approvalFirst ? "Approved" : "Rejected", StateOf(Own(iep)));
        Assert.Single(await HistoryAsync(w.Huda, iep), h => Text(h, "kind") is "PendingObjectiveApproved" or "PendingObjectiveRejected");
        await DrainOutboxAsync();
        Assert.Equal(approvalFirst ? 1 : 0, (await ItemsAsync(w.Layla, $"{Catalog}/own-text")).Length);
        Assert.Equal(approvalFirst ? 0 : 1, (await ToldAsync(w.Mohamed, RejectedKey)).Length);
    }
}
