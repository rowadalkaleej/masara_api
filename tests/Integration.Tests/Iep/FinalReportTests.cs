using System.Net;
using System.Text.Json;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 102: the Draft of the final report that the system prepares when an IEP is Completed, and what a reopening does to it.</summary>
public sealed class FinalReportTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string IepReopened = "iep.reports.iep_reopened";
    private const string Why = "عاد الطالب.";

    [Fact]
    public async Task WhenASupervisorCompletesTheIep_ADraftCoversTheWholeOfIt_FromTheBaselines_WithWhatGoesOn()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await ShowAsync(r.Huda, r.Iep, "Progress");
        await MeasureAsync(r, Looks, baseline: 1);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 5), Score(Own(r.Iep, Looks), 7));
        await MasterAsync(r, Says);
        JsonElement next = await PrepareNextAsync(r.Huda, r.Iep);

        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));

        JsonElement draft = await OnlyDraftAsync(r.Huda);
        Assert.Equal(("Final", "Draft", true), (Text(draft, "kind"), Text(draft, "status"), IsNull(draft.GetProperty("created"), "by")));
        Assert.Equal((Today, Today), (Text(ContentOf(draft), "firstDay"), Text(ContentOf(draft), "lastDay")));
        JsonElement progress = Skill(draft, Looks).GetProperty("progress");
        Assert.Equal((1m, 7m), (ValueOf(progress, "start"), ValueOf(progress, "now")));
        Assert.Equal(1, Number(ContentOf(draft).GetProperty("headline"), "masteredInPeriod"));

        // Nobody has chosen yet what goes on.
        Assert.False(Skill(draft, Looks).TryGetProperty("carriesOver", out _));
        await ReadAsync(TryPostAsync(r.Huda, next, "carry-over", new { objectiveIds = new[] { Id(Own(r.Iep, Looks)) } }));
        draft = await GetAsync(r.Huda, ReportUrl(draft));
        Assert.Equal((true, false), (Is(Skill(draft, Looks), "carriesOver"), Is(Skill(draft, Says), "carriesOver")));

        await DrainOutboxAsync();
        Assert.Empty(await ListAsync(father, MyReports(r.World.Student)));
        Assert.Empty(await ToldAsync(father, PublishedKey));
        await PublishDraftAsync(r.Huda, draft);
        JsonElement read = await GetAsync(father, MyReport(r.World.Student, draft));
        Assert.Equal(("Final", true), (Text(read, "kind"), Is(Skill(read, Looks), "carriesOver")));
    }

    [Fact]
    public async Task WhenTheIepEndsByItself_ThereIsADraftToo_ToTheDayItEnded()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));

        // The day after the grace period.
        MoveToDate("2030-02-05", 1);
        await RunCompletionsAsync();

        using HttpClient huda = await LaterAsync("huda");
        JsonElement draft = await OnlyDraftAsync(huda);
        Assert.Equal(("Final", Today, "2030-02-05"), (Text(draft, "kind"), Text(ContentOf(draft), "firstDay"), Text(ContentOf(draft), "lastDay")));
        JsonElement line = (await HistoryAsync(huda, r.Iep)).Single(l => Text(l, "kind") == "ReportPrepared");
        Assert.True(IsNull(line, "by"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThereIsNone_OfACancelledIep_NorWithoutACompleteSession(bool isCancelled)
    {
        using Recording r = await RecordingAsync();
        if (isCancelled)
        {
            await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        }

        await ReadAsync(isCancelled ? TryCancelIepAsync(r.Huda, r.Iep) : TryEndAnywayAsync(r.Huda, r.Iep));

        Assert.Empty(await ListAsync(r.Huda, ReportsOf(r.Iep)));
    }

    [Fact]
    public async Task APublishedOne_StaysReadableWithTheDayOfTheReopening_AndTheNextEndPreparesItsNextVersion()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        await ShowAsync(r.Huda, r.Iep, "Progress");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        JsonElement first = await PublishDraftAsync(r.Huda, await OnlyDraftAsync(r.Huda));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(father, PublishedKey));

        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End, Why));
        await DrainOutboxAsync();

        JsonElement read = await GetAsync(father, MyReport(r.World.Student, first));
        Assert.Equal((Id(first), Today, true), (Id(read), Text(read, "iepReopenedOn"), IsNull(read, "updatedOn")));
        Assert.True(Is(read, "newFinalReportComes"));
        Assert.DoesNotContain(Why, read.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(Today, Text(Assert.Single(await ListAsync(father, MyReports(r.World.Student))), "iepReopenedOn"));
        Assert.Single(await ToldAsync(father, PublishedKey));
        Assert.Empty(await ToldAsync(father, UpdatedKey));
        JsonElement marked = await GetAsync(sara, ReportUrl(first));
        Assert.Equal(("Published", Today, Why), (Text(marked, "status"), Text(marked, "iepReopenedOn"), Text(marked, "iepReopeningReason")));
        marked = await GetAsync(r.Huda, ReportUrl(first));
        Assert.Equal((true, false, true), (Is(marked, "newFinalReportComes"), Is(marked, "canMakeNewVersion"), Is(marked, "canWithdraw")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, IepReopened, TryNewVersionAsync(r.Huda, first));

        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));

        JsonElement next = await OnlyDraftAsync(r.Huda);
        Assert.Equal((2, Id(first)), (Number(next, "versionNumber"), next.GetProperty("followsId").GetGuid()));
        Assert.True(Is(await GetAsync(father, MyReport(r.World.Student, first)), "newFinalReportComes"));
        JsonElement refused = await ReadAsync(TryNewVersionAsync(r.Huda, first), HttpStatusCode.Conflict);
        Assert.Equal(("iep.reports.new_version_exists", Id(next)), (Text(refused, "code"), refused.GetProperty("draftId").GetGuid()));
        next = await PublishDraftAsync(r.Huda, next);
        await DrainOutboxAsync();
        Assert.Equal(
            [("Published", null), ("Replaced", Today)],
            next.GetProperty("versions").EnumerateArray().Select(v => (Text(v, "status"), Text(v, "iepReopenedOn"))));
        read = await GetAsync(father, MyReport(r.World.Student, first));
        Assert.Equal((Id(next), Today, true), (Id(read), Text(read, "updatedOn"), IsNull(read, "iepReopenedOn")));
        Assert.False(Is(read, "newFinalReportComes") || Is(await GetAsync(r.Huda, ReportUrl(first)), "newFinalReportComes"));
        Assert.Single(await ToldAsync(father, UpdatedKey));
    }

    [Fact]
    public async Task ADraft_IsDiscardedByTheSystem_WhenTheIepIsReopened_AndTheNextEndLeavesOneDraft()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        JsonElement draft = await OnlyDraftAsync(r.Huda);

        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End, Why));

        Assert.Empty(await ListAsync(r.Huda, ToPublish));
        JsonElement discarded = (await GetAsync(r.Huda, ReportUrl(draft))).GetProperty("discarded");
        Assert.Equal(("IepReopened", true, true), (Text(discarded, "code"), IsNull(discarded, "reason"), IsNull(discarded, "by")));
        JsonElement line = (await HistoryAsync(r.Mohamed, r.Iep)).Single(l => Text(l, "kind") == "ReportDiscardedBySystem");
        Assert.True(IsNull(line, "by"));
        Assert.Contains(("reasonCode", null, "IepReopened"), ChangesOf(line));

        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        JsonElement second = await OnlyDraftAsync(r.Huda);
        Assert.Equal((1, true), (Number(second, "versionNumber"), IsNull(second, "followsId")));

        // A Draft that follows a published one is discarded too, and one that was withdrawn has no next version.
        second = await PublishDraftAsync(r.Huda, second);
        await ReadAsync(TryNewVersionAsync(r.Huda, second), HttpStatusCode.Created);
        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End, Why));
        Assert.Empty(await ListAsync(r.Huda, ToPublish));
        await ReadAsync(TryWithdrawAsync(r.Huda, second));
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        Assert.Equal(1, Number(await OnlyDraftAsync(r.Huda), "versionNumber"));
    }

    [Fact]
    public async Task OnceTheDraftAfterAReopeningIsDiscarded_ASupervisorMakesTheNextVersion_OfTheWholeIep()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        JsonElement first = await PublishDraftAsync(r.Huda, await OnlyDraftAsync(r.Huda));
        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End, Why));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient father = await FatherAsync();
        await ReadAsync(TryEndAnywayAsync(huda, r.Iep));
        await ReadAsync(TryDiscardAsync(huda, await OnlyDraftAsync(huda), "لا داعي."));

        JsonElement marked = await GetAsync(huda, ReportUrl(first));
        Assert.Equal((false, true), (Is(marked, "newFinalReportComes"), Is(marked, "canMakeNewVersion")));
        Assert.False(Is(await GetAsync(father, MyReport(r.World.Student, first)), "newFinalReportComes"));

        JsonElement next = await ReadAsync(TryNewVersionAsync(huda, first), HttpStatusCode.Created);

        Assert.Equal(("Final", 2, Id(first)), (Text(next, "kind"), Number(next, "versionNumber"), next.GetProperty("followsId").GetGuid()));
        Assert.Equal((Today, Wednesday), (Text(ContentOf(next), "firstDay"), Text(ContentOf(next), "lastDay")));
        Assert.Equal(("huda", true), (NameOf(next.GetProperty("created").GetProperty("by")), IsNull(ContentOf(next), "message")));
        marked = await GetAsync(huda, ReportUrl(first));
        Assert.Equal((true, false), (Is(marked, "newFinalReportComes"), Is(marked, "canMakeNewVersion")));
        await PublishDraftAsync(huda, next);
        Assert.Equal(Id(next), Id(await GetAsync(father, MyReport(r.World.Student, first))));
    }

    [Fact]
    public async Task WithdrawingAReportFromBeforeAReopening_LeavesTheNewDraft_AsAReportOfItsOwn()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        JsonElement first = await PublishDraftAsync(r.Huda, await OnlyDraftAsync(r.Huda));
        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End, Why));
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        JsonElement next = await ReadAsync(TryCommentAsync(r.Huda, await OnlyDraftAsync(r.Huda), Letter));
        Assert.Equal(2, Number(next, "versionNumber"));

        JsonElement withdrawn = await ReadAsync(TryWithdrawAsync(r.Huda, first));

        Assert.Equal(Id(first), Id(Assert.Single(withdrawn.GetProperty("versions").EnumerateArray().ToArray())));
        JsonElement own = await OnlyDraftAsync(r.Huda);
        Assert.Equal((Id(next), "Draft", 1, true), (Id(own), Text(own, "status"), Number(own, "versionNumber"), IsNull(own, "followsId")));
        Assert.Equal(Letter, Text(ContentOf(own), "message"));
        Assert.Equal(Id(next), Id(Assert.Single(own.GetProperty("versions").EnumerateArray().ToArray())));
        Assert.DoesNotContain(await HistoryAsync(r.Huda, r.Iep), l => Text(l, "kind") == "ReportDiscardedBySystem");

        // The guardians get it as a new report, and the old one stays gone.
        await DrainOutboxAsync();
        await ReadAsync(TryPublishAsync(r.Huda, own));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(father, UpdatedKey));
        Assert.True(IsNull(await GetAsync(father, MyReport(r.World.Student, own)), "updatedOn"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(father, MyReport(r.World.Student, first)));
    }

    [Fact]
    public async Task WhenTheReopenedIepIsCancelled_NoNewFinalReportComes_AndTheOldOneKeepsItsDay()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        JsonElement report = await PublishDraftAsync(r.Huda, await OnlyDraftAsync(r.Huda));
        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End, Why));

        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));

        JsonElement marked = await GetAsync(r.Huda, ReportUrl(report));
        foreach (JsonElement read in new[] { marked, await GetAsync(father, MyReport(r.World.Student, report)) })
        {
            Assert.Equal((Today, false), (Text(read, "iepReopenedOn"), Is(read, "newFinalReportComes")));
        }

        Assert.False(Is(marked, "canMakeNewVersion"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.reports.active_or_completed_only", TryNewVersionAsync(r.Huda, report));
    }

    private static async Task<JsonElement> OnlyDraftAsync(HttpClient supervisor) =>
        await ReadDraftAsync(supervisor, Assert.Single(await ListAsync(supervisor, ToPublish)));

    private static async Task<JsonElement> PublishDraftAsync(HttpClient supervisor, JsonElement draft) =>
        await ReadAsync(TryPublishAsync(supervisor, await ReadAsync(TryCommentAsync(supervisor, draft, Letter))));
}
