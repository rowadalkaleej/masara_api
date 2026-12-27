using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 85: activating the next IEP completes the current one at the same moment, once the Supervisor named it.</summary>
public sealed class NextIepActivationTests(ApiFactory factory) : ClassTestBase(factory)
{
    private const string AnotherActive = "iep.activation.another_active";
    private const string SentKey = "iep.pending_objective_sent";
    private const string RejectedKey = "iep.pending_objective_rejected";
    private const string NoticeKey = "iep.notice_started";
    private const string ToReadKey = "iep.to_read";

    [Fact]
    public async Task ThePageBefore_SaysWhichIepEnds_AndWhatOnIt_AndTheActivationHasToNameIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", ForAll(time)));
        iep = await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => s["transitionPlan"] = "Required")));
        JsonElement next = await NextAsync(w, iep);

        JsonElement before = await ActivationAsync(w.Huda, next);

        JsonElement ends = before.GetProperty("ends");
        Assert.Equal((Id(iep), Id(iep)), (before.GetProperty("activeIepId").GetGuid(), Id(ends)));
        Assert.Equal((InDays(0), InDays(200)), (Text(ends, "startDate"), Text(ends, "endDate")));
        Assert.Equal([("PendingObjective", "Tells a story"), ("AccommodationSuggestion", "Entry TIME")],
            ends.GetProperty("rejected").EnumerateArray().Select(x => (Text(x, "kind"), Text(x.GetProperty("name"), "en"))));
        Assert.Equal(["TransitionPlan"], ends.GetProperty("unfinished").EnumerateArray().Select(x => Text(x, "section")));

        // Without the name of the Active IEP, or with another one, nothing happens.
        foreach (Func<Task<HttpResponseMessage>> stale in new Func<Task<HttpResponseMessage>>[]
        {
            () => TryActivateAsync(w.Huda, next, InDays(300)), () => TryActivateNextAsync(w.Huda, next, Guid.CreateVersion7(), InDays(300)),
            () => TryActivateNextAsync(w.Huda, next, Id(next), InDays(300)),
        })
        {
            JsonElement refused = await ReadAsync(stale(), HttpStatusCode.Conflict);
            Assert.Equal((AnotherActive, Id(iep)), (Text(refused, "code"), refused.GetProperty("activeIepId").GetGuid()));
        }

        // Nor does it when the next one is refused for something else: it requires the transition plan too.
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.activation.incomplete", TryActivateNextAsync(w.Huda, next, Id(iep), InDays(300)));
        Assert.Equal(["Draft", "Active"], await StatusesAsync(w));
        Assert.Equal(0, await RaisedAsync("IepEnded"));
    }

    [Fact]
    public async Task TheNextOneBecomesActive_AndTheCurrentOneCompleted_AtTheSameMoment_AndEverybodyIsToldOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(time)));
        iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), InDays(10)));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await RunJobAsync("iep.end-notices");
        JsonElement next = await NextAsync(w, iep);

        // The Supervisors are told of what waits before it is rejected.
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, SentKey, waiting: 1, handled: 0);
        await AssertWaitingAsync(w.Huda, NoticeKey, waiting: 1, handled: 0);
        int edits = (await EditsToldAsync(w.Mohamed)).Length;
        int classes = (await ToldAsync(c.Noura, ClassKey)).Length;
        int shown = (await ToldAsync(guardian, ToReadKey)).Length;

        JsonElement active = await ReadAsync(TryActivateNextAsync(w.Huda, next, Id(iep), InDays(300)));

        Assert.Equal(("Active", InDays(0), InDays(300)), (Text(active, "status"), Text(active, "startDate"), Text(active, "endDate")));
        JsonElement current = await GetAsync(w.Huda, IepUrl(Id(iep)));
        JsonElement ended = current.GetProperty("ended");
        Assert.Equal(("Completed", "NextActivated", "huda", InDays(10)),
            (Text(current, "status"), Text(ended, "how"), NameOf(ended.GetProperty("by")), Text(current, "endDate")));
        Assert.Equal(["Active", "Completed"], await StatusesAsync(w));

        // By the rules of an IEP that ends by itself.
        Assert.Equal(("Rejected", "IepEnded"), (StateOf(Own(current)), Text(Own(current).GetProperty("ownText"), "rejectCode")));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep)).Single(l => Text(l, "kind") == "Completed");
        JsonElement activated = (await HistoryAsync(w.Mohamed, next))[0];
        Assert.Equal([("status", "Active", "Completed"), ("how", null, "NextActivated"), ("sessionsNotHeld", null, "4")], ChangesOf(line));
        Assert.Equal(("huda", "Activated", Text(line, "at")), (NameOf(line.GetProperty("by")), Text(activated, "kind"), Text(activated, "at")));
        string raised = await Factory.ScalarAsync<string>("select content::text from shared.outbox_messages where type like 'Iep.Contracts.Ieps.IepEnded,%'");
        Assert.Contains("NextActivated", raised, StringComparison.Ordinal);

        // One message for each about the one act, of the next IEP. What asked for work on the current one is handled.
        await DrainOutboxAsync();
        JsonElement[] told = await EditsToldAsync(w.Mohamed);
        Assert.Equal((edits + 1, IepLink(next)), (told.Length, Text(told[0], "link")));
        Assert.Equal(classes + 1, (await ToldAsync(c.Noura, ClassKey)).Length);
        Assert.Equal(shown + 1, (await ToldAsync(guardian, ToReadKey)).Length);
        await AssertWaitingAsync(w.Huda, SentKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(w.Huda, NoticeKey, waiting: 0, handled: 1);
        Assert.Single(await ToldAsync(w.Mohamed, RejectedKey));
        Assert.Equal("TIME:New", Marked(await GetAsync(c.Noura, ClassUrl(w.Student))));
    }

    [Fact]
    public async Task WhenTheNamedOneEndedMeanwhile_TheNextOneIsActivatedAllTheSame()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        JsonElement next = await NextAsync(w, iep);
        await ReadAsync(TryCompleteAsync(w.Layla, iep));

        JsonElement before = await ActivationAsync(w.Huda, next);
        Assert.True(IsNull(before, "ends") && IsNull(before, "activeIepId"));
        await ReadAsync(TryActivateNextAsync(w.Huda, next, Id(iep), InDays(300)));

        Assert.Equal("ByHand", Text((await GetAsync(w.Huda, IepUrl(Id(iep)))).GetProperty("ended"), "how"));
        Assert.Equal(1, await RaisedAsync("IepEnded"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ActivatingTheNextOne_AndTheJobThatCompletesTheCurrentOne_AtOnce_EndItOnce(bool activateFirst)
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, await DraftAsync(w)), InDays(20)));
        JsonElement next = await NextAsync(w, iep);
        await DrainOutboxAsync();
        MoveTo(28, 10);
        using HttpClient huda = await LaterAsync("huda");
        Func<Task<HttpResponseMessage>> activate = () => TryActivateNextAsync(huda, next, Id(iep), InDays(100));

        HttpResponseMessage[] answers = await InTurnAsync(w, activateFirst ? [activate, JobAsync] : [JobAsync, activate]);

        await ReadAsync(Task.FromResult(answers[activateFirst ? 0 : 1]));
        Assert.Equal(["Active", "Completed"], (await ListIepsAsync(huda, w.Student)).Select(i => Text(i, "status")));
        Assert.Equal(activateFirst ? "NextActivated" : "ByItself", Text((await GetAsync(huda, IepUrl(Id(iep)))).GetProperty("ended"), "how"));
        Assert.Equal(1, await RaisedAsync("IepEnded"));

        async Task<HttpResponseMessage> JobAsync()
        {
            await RunCompletionsAsync();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    /// <summary>The next IEP of this Active one, with an objective, so that it can be activated.</summary>
    private static async Task<JsonElement> NextAsync(SectionWorld w, JsonElement iep)
    {
        JsonElement next = await PrepareNextAsync(w.Huda, iep);
        return await ReadAsync(TryPostAsync(w.Huda, next, "carry-over", new { objectiveIds = new[] { Id(Own(iep, "Counts to ten")) } }));
    }

    private static async Task<IEnumerable<string?>> StatusesAsync(SectionWorld w) => (await ListIepsAsync(w.Huda, w.Student)).Select(i => Text(i, "status"));

    /// <summary>The last one first.</summary>
    private static async Task<JsonElement[]> EditsToldAsync(HttpClient client) =>
    [
        .. (await GetAsync(client, "/api/v1/notifications/me?pageSize=100")).GetProperty("page").GetProperty("items").EnumerateArray()
            .Where(n => Text(n, "templateKey") == ServiceEditedKey),
    ];
}
