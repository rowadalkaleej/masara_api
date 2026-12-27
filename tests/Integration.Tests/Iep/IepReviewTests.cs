using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 84: the reviews of an Active IEP. Huda is the Supervisor, and Mohamed is on the care team. The IEP has the goals
/// COM and MOT.</summary>
public sealed class IepReviewTests(ApiFactory factory) : IepReviewTestBase(factory)
{
    private const string NoReview = "iep.reviews.not_found";
    private const string NoFile = "iep.reviews.file_not_found";
    private const string PerGoal = "iep.reviews.decision_per_goal";
    private const string CareTeamOnly = "iep.reviews.care_team_only";

    [Fact]
    public async Task TheSupervisors_RecordReviews_WithADecisionForEachGoal_AndEveryReaderReadsThem()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await TwoGoalsAsync(w);
        await DrainOutboxAsync();
        int told = (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length;
        Assert.Empty(ReviewsOf(iep));
        Assert.True(Is(iep.GetProperty("reviews"), "canRecord"));

        JsonElement read = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(-3), " يحتاج وقتا أطول ", "Continue", "Change"), Version(iep)));

        JsonElement review = Assert.Single(ReviewsOf(read));
        Assert.Equal((InDays(-3), "يحتاج وقتا أطول", "huda"), (Text(review, "reviewedOn"), Text(review, "recommendations"), NameOf(review.GetProperty("recordedBy"))));
        AssertNow(review, "recordedAt");
        Assert.True(IsNull(review, "correctedBy") && IsNull(review, "correctedAt") && IsNull(review, "file"));
        Assert.Equal([("COM", "Continue"), ("MOT", "Change")], DecisionsOf(review));
        Assert.Empty(review.GetProperty("views").EnumerateArray());

        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal(("ReviewRecorded", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("recommendations", null, "يحتاج وقتا أطول"), ("decision", null, "Continue"), ("decision", null, "Change")], ChangesOf(line));
        Assert.Equal([InDays(-3), $"Entry COM ({InDays(-3)})", $"Entry MOT ({InDays(-3)})"], AboutOf(line));

        // The care team is told as of every edit, and nobody else is told of the review.
        await DrainOutboxAsync();
        Assert.Equal(told + 1, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);
        foreach (HttpClient other in new[] { w.Huda, reem, w.Layla, sara, w.Omar })
        {
            Assert.Empty(await ToldAsync(other, ServiceEditedKey));
        }

        // The Head Supervisor records another one. The latest day comes first.
        await ReadAsync(TryPostAsync(w.Layla, iep, "reviews", Review(iep, InDays(0), "أحسن", "Continue", "Continue")));
        foreach ((HttpClient reader, bool records) in new[] { (w.Huda, true), (w.Layla, true), (w.Mohamed, false), (sara, false), (w.Ahmed, false) })
        {
            read = await OnlyIepAsync(reader, w.Student);
            Assert.Equal([(InDays(0), "layla"), (InDays(-3), "huda")], ReviewsOf(read).Select(r => (Text(r, "reviewedOn"), NameOf(r.GetProperty("recordedBy")))));
            Assert.Equal(records, Is(read.GetProperty("reviews"), "canRecord"));
            Assert.All(ReviewsOf(read), r => Assert.Equal(records, Is(r, "canChange")));
        }
    }

    [Fact]
    public async Task OnlyASupervisor_RecordsCorrectsOrRemovesAReview_AndTheGuardianHasNoPartInIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await TwoGoalsAsync(w);
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0))));
        (string url, object body) = (UrlOfReview(iep), Review(iep, InDays(0), "غيره", "Stop", "Stop"));

        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Post, "reviews", body), (HttpMethod.Put, url, body), (HttpMethod.Delete, url, null));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryAttachAsync(w.Mohamed, iep, url));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryAttachAsync(w.Omar, iep, url));

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, guardian.GetAsync(TestApi.Url(IepUrl(Id(iep)))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPostAsync(guardian, iep, "reviews", body));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPutAsync(guardian, iep, $"{url}/my-view", new { text = "رأيي" }));
        Assert.Equal([("COM", "Continue"), ("MOT", "Continue")], DecisionsOf(Assert.Single(ReviewsOf(await OnlyIepAsync(w.Huda, w.Student)))));
    }

    [Fact]
    public async Task AReview_IsOfAnActiveIep_AndIsChecked()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement draft = await DraftAsync(w);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.reviews.active_only", TryPostAsync(w.Huda, draft, "reviews", Review(draft, InDays(0))));
        Assert.False(Is(draft.GetProperty("reviews"), "canRecord"));
        JsonElement iep = await TwoGoalsAsync(w, draft);
        Guid[] goals = GoalsOf(iep);
        int lines = (await HistoryAsync(w.Huda, iep)).Length;

        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "reviews", new { recommendations = " " }), "reviewedOn", "recommendations", "decisions");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0), new string('a', 2001))), "recommendations");
        await AssertInvalidAsync(RecordAsync((goals[0], "Continue"), (goals[1], "Continue"), (goals[1], "Stop")), "decisions");
        foreach (string? decision in new[] { "Mastered", "continue", "1", "", null })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "validation.failed", RecordAsync((goals[0], decision), (goals[1], "Continue")));
        }

        // Each goal of the IEP, and no other. The answer names them.
        JsonElement refused = await ReadAsync(RecordAsync((goals[0], "Continue")), HttpStatusCode.BadRequest);
        Assert.Equal(PerGoal, Text(refused, "code"));
        Assert.Equal(goals, refused.GetProperty("goalIds").EnumerateArray().Select(g => g.GetGuid()));
        await AssertRefusedAsync(
            HttpStatusCode.BadRequest, PerGoal, RecordAsync((goals[0], "Continue"), (goals[1], "Continue"), (Guid.CreateVersion7(), "Continue")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.reviews.in_future", TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(1))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0)), Version(iep) + 1));

        JsonElement read = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Empty(ReviewsOf(read));
        Assert.Equal(lines, (await HistoryAsync(w.Huda, iep)).Length);

        // Without any review the IEP is completed as ever.
        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0))));

        Task<HttpResponseMessage> RecordAsync(params (Guid Goal, string? Decision)[] decisions) => TryPostAsync(w.Huda, iep, "reviews",
            new { reviewedOn = InDays(0), recommendations = "نعم", decisions = decisions.Select(d => new { goalId = d.Goal, decision = d.Decision }) });
    }

    [Fact]
    public async Task AGoalThatIsAddedLater_IsNotInAnEarlierReview_AndIsNeededInTheNextOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(-1))));
        JsonElement more = await AddGoalAsync(w, iep);
        Assert.Equal(["COM"], DecisionsOf(Assert.Single(ReviewsOf(more))).Select(d => d.Goal));

        // The earlier review is corrected for the goals that it had.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, PerGoal, TryPutAsync(w.Huda, iep, UrlOfReview(iep), Review(more, InDays(-1))));
        JsonElement read = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOfReview(iep), Review(iep, InDays(-1), "نعم", "Change")));
        Assert.Equal([("COM", "Change")], DecisionsOf(Assert.Single(ReviewsOf(read))));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, PerGoal, TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0))));
        read = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(more, InDays(0))));
        Assert.Equal([2, 1], ReviewsOf(read).Select(r => DecisionsOf(r).Length));
    }

    [Fact]
    public async Task ACorrectedReview_KeepsWhoRecordedItAndTheViews_AndTheHistoryKeepsWhatItSaid()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await TwoGoalsAsync(w);
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(-2), "الأول", "Continue", "Continue")));
        string url = UrlOfReview(iep);
        await ReadAsync(TryPutAsync(w.Mohamed, iep, $"{url}/my-view", new { text = "تحسّن" }));
        int lines = (await HistoryAsync(w.Huda, iep)).Length;

        JsonElement read = await ReadAsync(TryPutAsync(w.Layla, iep, url, Review(iep, InDays(-1), "الثاني", "Continue", "Stop")));

        JsonElement review = Assert.Single(ReviewsOf(read));
        Assert.Equal((InDays(-1), "الثاني", "huda", "layla"),
            (Text(review, "reviewedOn"), Text(review, "recommendations"), NameOf(review.GetProperty("recordedBy")), NameOf(review.GetProperty("correctedBy"))));
        AssertNow(review, "correctedAt");
        Assert.Equal([("COM", "Continue"), ("MOT", "Stop")], DecisionsOf(review));
        Assert.Equal("تحسّن", Text(Assert.Single(ViewsOf(review)), "text"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("ReviewCorrected", "layla"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal(
            [("reviewedOn", InDays(-2), InDays(-1)), ("recommendations", "الأول", "الثاني"), ("decision", "Continue", "Stop")], ChangesOf(line));
        Assert.Equal([InDays(-2), InDays(-2), $"Entry MOT ({InDays(-2)})"], AboutOf(line));

        // The same once more is no edit.
        await ReadAsync(TryPutAsync(w.Huda, iep, url, Review(iep, InDays(-1), "الثاني", "Continue", "Stop")));
        Assert.Equal(lines + 1, (await HistoryAsync(w.Huda, iep)).Length);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.reviews.in_future", TryPutAsync(w.Huda, iep, url, Review(iep, InDays(1))));
        await AssertRefusedAsync(
            HttpStatusCode.NotFound, NoReview, TryPutAsync(w.Huda, iep, $"reviews/{Guid.CreateVersion7()}", Review(iep, InDays(0))));
    }

    [Fact]
    public async Task ARemovedReview_GoesWithItsViews_AndTheHistoryKeepsAllOfIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await TwoGoalsAsync(w);
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0), "خطأ", "Continue", "Stop")));
        string url = UrlOfReview(iep);
        await ReadAsync(TryPutAsync(w.Mohamed, iep, $"{url}/my-view", new { text = "تحسّن" }));
        JsonElement read = await ReadAsync(TryAttachAsync(w.Huda, iep, url, "review.pdf"));
        string file = FileUrlOf(read);

        read = await ReadAsync(TryDeleteAsync(w.Huda, iep, url, Version(read)));

        Assert.Empty(ReviewsOf(read));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal(("ReviewRemoved", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal(
            [("recommendations", "خطأ", null), ("decision", "Continue", null), ("decision", "Stop", null), ("view", "تحسّن", null), ("reviewFile", "review.pdf", null)],
            ChangesOf(line));
        Assert.Contains("Mohamed", AboutOf(line)[3], StringComparison.OrdinalIgnoreCase);

        // The file is not deleted, but no longer there for who does not supervise.
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoFile, w.Mohamed.GetAsync(TestApi.Url($"{file}/file")));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.iep_review_files where \"ReviewId\" is null and \"ReplacedAt\" is not null"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoReview, TryDeleteAsync(w.Huda, iep, url));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoReview, TryPutAsync(w.Mohamed, iep, $"{url}/my-view", new { text = "تحسّن" }));
    }

    [Fact]
    public async Task ACareTeamMember_AddsOneViewOfTheirOwn_AndEditsIt_AndNoOther()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement iep = await TwoGoalsAsync(w);
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0))));
        string view = $"{UrlOfReview(iep)}/my-view";
        Assert.True(CanAddView(await OnlyIepAsync(w.Mohamed, w.Student)));

        await AssertInvalidAsync(TryPutAsync(w.Mohamed, iep, view, new { text = " " }), "text");
        await AssertInvalidAsync(TryPutAsync(w.Mohamed, iep, view, new { text = new string('a', 2001) }), "text");
        await ReadAsync(TryPutAsync(w.Mohamed, iep, view, new { text = " تحسّن في النطق " }, Version(iep)));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("ReviewViewWritten", w.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("view", null, "تحسّن في النطق")], ChangesOf(line));

        // Rami's is another one, and leaves the first as it is. Each edits only their own.
        JsonElement read = await ReadAsync(TryPutAsync(rami, iep, view, new { text = "يشارك أكثر" }));
        Assert.False(CanAddView(read));
        Assert.Equal([(w.MohamedId, "تحسّن في النطق", false), (ramiId, "يشارك أكثر", true)], Views(read));
        read = await ReadAsync(TryPutAsync(w.Mohamed, iep, view, new { text = "تحسّن كثيرا" }));
        Assert.Equal([(w.MohamedId, "تحسّن كثيرا", true), (ramiId, "يشارك أكثر", false)], Views(read));
        AssertNow(ViewsOf(ReviewsOf(read)[0])[0], "changedAt");
        Assert.True(IsNull(ViewsOf(ReviewsOf(read)[0])[1], "changedAt"));
        Assert.Equal([("view", "تحسّن في النطق", "تحسّن كثيرا")], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));

        // A Supervisor and a Branch Manager read the views.
        foreach (HttpClient reader in new[] { w.Huda, w.Layla, sara, w.Ahmed })
        {
            read = await OnlyIepAsync(reader, w.Student);
            Assert.Equal((2, false), (Views(read).Length, CanAddView(read)));
            Assert.All(Views(read), v => Assert.False(v.CanEdit));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, CareTeamOnly, TryPutAsync(reader, iep, view, new { text = "رأي" }));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPutAsync(w.Omar, iep, view, new { text = "رأي" }));

        // Who left the care team keeps their view on the review, and no longer reaches it.
        await RemoveMemberAsync(w.Huda, w.Student, ramiId);
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPutAsync(rami, iep, view, new { text = "رأي" }));
        Assert.Equal(2, Views(await OnlyIepAsync(w.Huda, w.Student)).Length);

        // Once the IEP ended nobody writes any more.
        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        read = await OnlyIepAsync(w.Mohamed, w.Student);
        Assert.Equal((false, false), (CanAddView(read), Views(read)[0].CanEdit));
    }

    [Fact]
    public async Task ASupervisorOnTheCareTeam_HasAViewToo()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid reemId = await Factory.UserIdAsync("reem@masara.test");
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, reemId, await Factory.RoleIdAsync(Teacher), Riyadh)).StatusCode);
        await AddMemberAsync(w.Huda, w.Student, reemId);
        JsonElement iep = await TwoGoalsAsync(w);
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0))));
        using HttpClient later = await LaterAsync("reem");

        Assert.True(CanAddView(await OnlyIepAsync(later, w.Student)));
        JsonElement read = await ReadAsync(TryPutAsync(later, iep, $"{UrlOfReview(iep)}/my-view", new { text = "من الصف" }));

        Assert.Equal([(reemId, "من الصف", true)], Views(read));
        Assert.True(Is(ReviewsOf(read)[0], "canChange"));
    }

    [Fact]
    public async Task TheSameMemberTwiceAtOnce_HasOneView()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await TwoGoalsAsync(w);
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0))));
        string view = $"{UrlOfReview(iep)}/my-view";

        HttpResponseMessage[] answers = await Task.WhenAll(
            TryPutAsync(w.Mohamed, iep, view, new { text = "الأول" }), TryPutAsync(w.Mohamed, iep, view, new { text = "الثاني" }));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Single(Views(await OnlyIepAsync(w.Mohamed, w.Student)));
        Assert.Equal(2, (await HistoryAsync(w.Huda, iep)).Count(l => Text(l, "kind") == "ReviewViewWritten"));
    }

    [Fact]
    public async Task ADecisionToStop_StopsNothing_AndNothingElseOnTheIepChanges()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement before = await TwoGoalsAsync(w);

        JsonElement read = await ReadAsync(TryPostAsync(w.Huda, before, "reviews", Review(before, InDays(0), "نتوقف", "Stop", "Stop")));

        Assert.All(ObjectivesOf(read), o => Assert.Equal(("NotStarted", true), (Text(o, "status"), IsNull(o, "stop"))));
        string[] changed = ["reviews", "version"];
        Assert.Equal(
            before.EnumerateObject().Where(p => !changed.Contains(p.Name)).Select(p => (p.Name, p.Value.GetRawText())),
            read.EnumerateObject().Where(p => !changed.Contains(p.Name)).Select(p => (p.Name, p.Value.GetRawText())));

        // Only the review is in the history, and no objective was stopped for another module.
        Assert.Equal("ReviewRecorded", Text((await HistoryAsync(w.Huda, before))[0], "kind"));
        Assert.DoesNotContain(await HistoryAsync(w.Huda, before), l => Text(l, "kind") == "ObjectiveStopped");
    }

    [Fact]
    public async Task AReview_HasOneFile_ByTheRulesOfTheClassTimetable()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await TwoGoalsAsync(w);
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(-1))));
        string earlier = UrlOfReview(iep);
        byte[] large = new byte[10 * 1024 * 1024 + 1];
        Pdf.CopyTo(large, 0);
        await AssertInvalidAsync(TryAttachAsync(w.Huda, iep, earlier, content: []), "file");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.reviews.file_too_large", TryAttachAsync(w.Huda, iep, earlier, content: large));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.reviews.file_type", TryAttachAsync(w.Huda, iep, earlier, content: Workbook()));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoReview, TryAttachAsync(w.Huda, iep, $"reviews/{Guid.CreateVersion7()}"));

        string first = FileUrlOf(await ReadAsync(TryAttachAsync(w.Huda, iep, earlier, "first.pdf")));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("ReviewFileAttached", Text(line, "kind"));
        Assert.Equal([("reviewFile", null, "first.pdf")], ChangesOf(line));
        Assert.Equal([InDays(-1)], AboutOf(line));

        // The file of another review takes nothing away.
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0))));
        await ReadAsync(TryAttachAsync(w.Huda, iep, UrlOfReview(iep), "other.pdf"));
        JsonElement read = await ReadAsync(TryAttachAsync(w.Layla, iep, earlier, "second.pdf"));
        Assert.Equal(["other.pdf", "second.pdf"], ReviewsOf(read).Select(r => Text(r.GetProperty("file"), "fileName")));
        Assert.Equal("first.pdf", Text(Assert.Single(ReviewsOf(read)[1].GetProperty("earlierFiles").EnumerateArray()), "fileName"));

        // Who reads the IEP opens the file that is there now. The one before is for the Supervisors, and so is the log.
        foreach (HttpClient reader in new[] { w.Mohamed, sara, w.Huda })
        {
            using HttpResponseMessage opened = await reader.GetAsync(TestApi.Url($"{FileUrlOf(read, 1)}/file"));
            Assert.Equal((HttpStatusCode.OK, "application/pdf"), (opened.StatusCode, opened.Content.Headers.ContentType?.MediaType));
        }

        Assert.Equal(3, (await ListAsync(w.Layla, $"{FileUrlOf(read, 1)}/openings")).Length);
        Assert.True(IsNull(ReviewsOf(await OnlyIepAsync(w.Mohamed, w.Student))[1], "earlierFiles"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoFile, w.Mohamed.GetAsync(TestApi.Url($"{first}/file")));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoFile, w.Mohamed.GetAsync(TestApi.Url($"{first}/openings")));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, w.Omar.GetAsync(TestApi.Url($"{first}/file")));
        using HttpResponseMessage again = await w.Huda.GetAsync(TestApi.Url($"{first}/file"));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task TheIep_SaysToASupervisorWhetherAReDiagnosisCanBeStarted_AndNothingStartsByItself()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await TwoGoalsAsync(w);

        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0), "نعيد التشخيص", "Stop", "Stop")));

        Assert.True(Is(iep, "canStartReDiagnosis"));
        Assert.False(Is(await OnlyIepAsync(w.Mohamed, w.Student), "canStartReDiagnosis"));
        await DrainOutboxAsync();
        Assert.Single(await ListAsync(w.Huda, $"{Diagnosis}/students/{w.Student}/educational-diagnoses"));

        await SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/students/{w.Student}/re-diagnoses", new { useNewVersionOf = Array.Empty<Guid>() }, HttpStatusCode.Created);
        Assert.False(Is(await OnlyIepAsync(w.Huda, w.Student), "canStartReDiagnosis"));
    }

    private static (string? Goal, string? Decision)[] DecisionsOf(JsonElement review) =>
        [.. review.GetProperty("decisions").EnumerateArray().Select(d => (Text(d.GetProperty("goal").GetProperty("domain"), "code"), Text(d, "decision")))];

    private static JsonElement[] ViewsOf(JsonElement review) => [.. review.GetProperty("views").EnumerateArray()];

    /// <summary>Those of the first review.</summary>
    private static (Guid Author, string? Text, bool CanEdit)[] Views(JsonElement iep) =>
        [.. ViewsOf(ReviewsOf(iep)[0]).Select(v => (Id(v.GetProperty("author")), Text(v, "text"), Is(v, "canEdit")))];

    private static bool CanAddView(JsonElement iep) => Is(ReviewsOf(iep)[0], "canAddView");

    /// <summary>What each change of a line belongs to.</summary>
    private static string[] AboutOf(JsonElement line) =>
        [.. line.GetProperty("changes").EnumerateArray().Select(c => Text(c.GetProperty("of"), "value") ?? Text(c.GetProperty("of"), "en")!)];

    private static string FileUrlOf(JsonElement iep, int review = 0) => $"{IepUrl(Id(iep))}/review-files/{Id(ReviewsOf(iep)[review].GetProperty("file"))}";

    private static async Task<HttpResponseMessage> TryAttachAsync(
        HttpClient client, JsonElement iep, string review, string fileName = "review.pdf", byte[]? content = null)
    {
        using MultipartFormDataContent form = new() { { new ByteArrayContent(content ?? Pdf), "file", fileName } };
        return await client.PutAsync(TestApi.Url($"{IepUrl(Id(iep))}/{review}/file"), form);
    }
}
