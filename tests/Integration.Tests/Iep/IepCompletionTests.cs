using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 83: an Active IEP is Completed, by itself after its grace period or by a Supervisor. Where the clock moves,
/// the IEP runs for 20 days more, with a grace period of 7.</summary>
public sealed class IepCompletionTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string ActiveOnly = "iep.completion.active_only";
    private const string SentKey = "iep.pending_objective_sent";
    private const string RejectedKey = "iep.pending_objective_rejected";
    private const string SuggestedKey = "iep.suggestion_waiting";

    [Fact]
    public async Task WhenTheGracePeriodRunsOut_TheSystemCompletesIt_AndRejectsWhatWaits()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await ActiveForTwentyDaysAsync(w);
        string endDate = InDays(20);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", new { accommodationId = time, forAllSubjects = true }));
        await DrainOutboxAsync();

        // 23:00 of the last day of the grace period, and two hours later, when it is still that day in UTC.
        MoveTo(27, 23);
        await RunCompletionsAsync();
        Assert.Equal("Active", await StatusAsync(iep));
        MoveTo(1, 1);
        await RunCompletionsAsync();

        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        JsonElement read = await OnlyIepAsync(huda, w.Student);
        JsonElement ended = read.GetProperty("ended");
        Assert.Equal(("Completed", endDate, "ByItself"), (Text(read, "status"), Text(read, "endDate"), Text(ended, "how")));
        Assert.True(IsNull(ended, "by") && IsNull(ended, "reason") && IsNull(read, "ending"));
        Assert.All(["canEdit", "canChangeEndDate", "canComplete", "canCancel", "canAddObjective"], can => Assert.False(Is(read, can), can));

        // Rejected by nobody, and the reason is a code.
        JsonElement own = Own(read).GetProperty("ownText");
        Assert.Equal(("Rejected", "IepEnded"), (Text(own, "state"), Text(own, "rejectCode")));
        Assert.True(IsNull(own, "rejectReason") && IsNull(own, "decidedBy") && !IsNull(own, "decidedAt"));
        JsonElement suggestion = Assert.Single(Accommodations(read, "suggested")).GetProperty("suggestion");
        Assert.Equal(("Rejected", "IepEnded"), (Text(suggestion, "status"), Text(suggestion, "rejectCode")));
        Assert.True(IsNull(suggestion, "reason") && IsNull(suggestion, "decidedBy") && !IsNull(suggestion, "decidedAt"));

        // The history says that the system did it.
        JsonElement[] lines = (await HistoryAsync(mohamed, iep))[..2];
        Assert.All(lines, l => Assert.True(IsNull(l, "by")));
        Assert.Equal([("status", "Active", "Completed"), ("how", null, "ByItself")], ChangesOf(lines.Single(l => Text(l, "kind") == "Completed")));
        Assert.Equal([("ownText", "Waiting", "Rejected"), ("reasonCode", null, "IepEnded")], ChangesOf(lines.Single(l => Text(l, "kind") == "PendingObjectiveRejected")));

        // The author is told as of any rejection. Nobody can send it again, so nothing handles the message.
        JsonElement told = Assert.Single(await ToldAsync(mohamed, RejectedKey));
        Assert.Contains("انتهت الخطة", Text(told, "bodyAr"), StringComparison.Ordinal);
        Assert.Contains("The IEP ended", Text(told, "bodyEn"), StringComparison.Ordinal);
        await AssertWaitingAsync(mohamed, RejectedKey, waiting: 1, handled: 0);
        await AssertWaitingAsync(huda, SentKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(huda, SuggestedKey, waiting: 0, handled: 1);

        // A second run changes nothing more.
        await RunCompletionsAsync();
        Assert.Equal(read.GetRawText(), (await OnlyIepAsync(huda, w.Student)).GetRawText());
        Assert.Equal(1, await RaisedAsync("IepEnded"));
        Assert.Contains("ByItself", await EndedEventAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AJobThatMissedDays_CompletesItOnItsNextRun_AlsoOfAStudentWhoLeft_AndDatesNothingBack()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActiveForTwentyDaysAsync(w);
        await WithdrawAsync(w.Ahmed, w.Student);

        MoveTo(60, 10);
        await RunCompletionsAsync();

        using HttpClient huda = await LaterAsync("huda");
        JsonElement ended = (await GetAsync(huda, IepUrl(Id(iep)))).GetProperty("ended");
        Assert.Equal("ByItself", Text(ended, "how"));
        Assert.InRange(ended.GetProperty("at").GetDateTimeOffset(), Factory.Clock.GetUtcNow().AddMinutes(-5), Factory.Clock.GetUtcNow());
        Assert.Contains(InDays(0), await EndedEventAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UntilTheJobRan_ItIsActive_AndASupervisorCanStillExtendIt()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActiveForTwentyDaysAsync(w);
        MoveTo(60, 10);
        using HttpClient huda = await LaterAsync("huda");

        await ReadAsync(TryMoveEndAsync(huda, iep, InDays(5)));
        await RunCompletionsAsync();

        Assert.Equal("Active", await StatusAsync(iep));
    }

    [Fact]
    public async Task AGracePeriod_IsNotShortenedUntilItIsOver()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActiveForTwentyDaysAsync(w);

        // The third day of the grace period.
        MoveTo(23, 10);
        using HttpClient huda = await LaterAsync("huda");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.grace_period.over", TryPutAsync(huda, iep, "settings", SettingsWith(iep, s => s["graceDays"] = 2)));
        await ReadAsync(TryPutAsync(huda, iep, "settings", SettingsWith(iep, s => s["graceDays"] = 3)));

        await RunCompletionsAsync();
        Assert.Equal("Active", await StatusAsync(iep));
        MoveTo(1, 1);
        await RunCompletionsAsync();
        Assert.Equal("Completed", await StatusAsync(iep));
    }

    [Fact]
    public async Task ASupervisorCompletesIt_AtAnyTime_OnceNothingWaitsForThem()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await AssertRefusedAsync(HttpStatusCode.Conflict, ActiveOnly, TryCompleteAsync(w.Huda, iep));
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100)));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        JsonElement own = Own(iep);
        iep = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", new { accommodationId = time, forAllSubjects = true }));
        Guid suggestion = Id(Assert.Single(Accommodations(iep, "suggested")).GetProperty("suggestion"));

        // Each thing is named, with what to decide on.
        JsonElement refused = await ReadAsync(TryCompleteAsync(w.Huda, iep), HttpStatusCode.Conflict);
        Assert.Equal("iep.completion.waiting", Text(refused, "code"));
        Assert.Equal(
            [("PendingObjective", Id(own), "Tells a story"), ("AccommodationSuggestion", suggestion, "Entry TIME")],
            refused.GetProperty("waiting").EnumerateArray().Select(x => (Text(x, "kind"), Id(x), Text(x.GetProperty("name"), "en"))));
        Assert.Equal("Active", await StatusAsync(iep));

        await ReadAsync(TryPostAsync(w.Huda, iep, $"suggestions/{suggestion}/approve", null));
        iep = await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, own));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryCompleteAsync(w.Layla, iep, Version(iep) + 1));

        JsonElement answer = await ReadAsync(TryCompleteAsync(w.Layla, iep, Version(iep)));

        JsonElement read = answer.GetProperty("iep");
        JsonElement ended = read.GetProperty("ended");
        Assert.Equal(("Completed", "ByHand", "layla", InDays(100)), (Text(read, "status"), Text(ended, "how"), NameOf(ended.GetProperty("by")), Text(read, "endDate")));
        AssertNow(ended, "at");
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("Completed", "layla"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("status", "Active", "Completed"), ("how", null, "ByHand")], ChangesOf(line));

        // What a Supervisor rejected before keeps their reason.
        Assert.Equal(("الهدف واسع جدا.", true), (Text(Own(read).GetProperty("ownText"), "rejectReason"), IsNull(Own(read).GetProperty("ownText"), "rejectCode")));
        Assert.Contains("ByHand", await EndedEventAsync(), StringComparison.Ordinal);
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryCompleteAsync(w.Huda, iep));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAnswer_SaysWhetherAReDiagnosisCanBeStarted_AndNothingStartsByItself(bool isOneOpen)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        if (isOneOpen)
        {
            await StartAsync(w.Huda, w.Student);
        }

        JsonElement answer = await ReadAsync(TryCompleteAsync(w.Huda, iep));

        Assert.Equal(!isOneOpen, Is(answer, "canStartReDiagnosis"));
        await DrainOutboxAsync();
        Assert.Equal(isOneOpen ? 2 : 1, (await ListAsync(w.Huda, $"{Diagnosis}/students/{w.Student}/educational-diagnoses")).Length);
        await SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/students/{w.Student}/re-diagnoses", new { useNewVersionOf = Array.Empty<Guid>() },
            isOneOpen ? HttpStatusCode.Conflict : HttpStatusCode.Created);
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranch_AndTheHeadSupervisor_CompleteOrCancelIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));

        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Post, "complete", null), (HttpMethod.Post, "cancel", new { reason = "خطأ" }));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryCompleteAsync(guardian, iep));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryCancelIepAsync(guardian, iep));

        JsonElement read = await OnlyIepAsync(w.Mohamed, w.Student);
        Assert.False(Is(read, "canComplete") || Is(read, "canCancel"));
        read = await OnlyIepAsync(w.Huda, w.Student);
        Assert.True(Is(read, "canComplete") && Is(read, "canCancel"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASupervisorAndTheJobAtOnce_EndItOnce(bool supervisorFirst)
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActiveForTwentyDaysAsync(w);
        await DrainOutboxAsync();
        MoveTo(28, 10);
        using HttpClient huda = await LaterAsync("huda");
        Func<Task<HttpResponseMessage>> byHand = () => TryCompleteAsync(huda, iep);

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            supervisorFirst ? [byHand, JobAsync] : [JobAsync, byHand]);

        if (supervisorFirst)
        {
            await ReadAsync(Task.FromResult(answers[0]));
        }
        else
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, Task.FromResult(answers[1]));
        }

        JsonElement read = await OnlyIepAsync(huda, w.Student);
        Assert.Equal(("Completed", supervisorFirst ? "ByHand" : "ByItself"), (Text(read, "status"), Text(read.GetProperty("ended"), "how")));
        Assert.Equal(1, (await HistoryAsync(huda, iep)).Count(l => Text(l, "kind") == "Completed"));
        Assert.Equal(1, await RaisedAsync("IepEnded"));

        async Task<HttpResponseMessage> JobAsync()
        {
            await RunCompletionsAsync();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private async Task<JsonElement> ActiveForTwentyDaysAsync(SectionWorld w) =>
        await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, await DraftAsync(w)), InDays(20)));

    private Task<string> StatusAsync(JsonElement iep) => Factory.ScalarAsync<string>("select \"Status\" from iep.ieps where \"Id\" = @id", ("id", Id(iep)));

    private Task<string> EndedEventAsync() =>
        Factory.ScalarAsync<string>("select content::text from shared.outbox_messages where type like 'Iep.Contracts.Ieps.IepEnded,%'");
}
