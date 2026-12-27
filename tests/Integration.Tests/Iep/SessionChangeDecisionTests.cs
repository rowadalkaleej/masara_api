using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 91: what a Supervisor decides about a proposed change of a session, and who is told.</summary>
public sealed class SessionChangeDecisionTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string NotWaiting = "iep.session_changes.not_waiting";
    private const string ProposedKey = "iep.session_change_proposed";
    private const string AcceptedKey = "iep.session_change_accepted";
    private const string RejectedKey = "iep.session_change_rejected";

    [Fact]
    public async Task Accepted_TheNewValueCounts_AndTheOldOneStaysOnTheChange_WhileTheSignatureStays()
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await ReadSessionAsync(r.Mohamed, await CompleteAsync(r, 0));
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(
            r.Mohamed, complete, RecordOf(Today, 30, "نص", "داخلي", Score(Own(r.Iep, Looks), 8, "أحسن"), Percent(Own(r.Iep, Answers), 1, 2, "Verbal"))));

        await ReadAsync(TryAcceptAsync(r.Huda, complete, ChangesIn(proposed)[0], Version(proposed)));

        JsonElement accepted = await ReadSessionAsync(r.Huda, complete);
        Assert.Equal(("Complete", $"{Answers}:1/2, {Looks}:8, {Says}:-, {Shares}:-", 30, "نص", "داخلي"), (Text(accepted, "status"), BoardOf(accepted), Number(accepted, "actualMinutes"),
            Text(accepted, "sessionNote"), Text(accepted, "internalNote")));
        Assert.Equal(("أحسن", "Verbal"),
            (Text(Card(accepted, Looks).GetProperty("result"), "note"), Text(Card(accepted, Answers).GetProperty("result"), "helpGiven")));
        Assert.Equal((r.World.MohamedId, complete.GetProperty("signedAt").GetRawText()),
            (Id(accepted.GetProperty("signedBy")), accepted.GetProperty("signedAt").GetRawText()));
        JsonElement change = Assert.Single(ChangesIn(accepted));
        Assert.Equal(("Accepted", "huda", false), (Text(change, "status"), NameOf(change.GetProperty("decidedBy")), IsNull(change, "decidedAt")));
        Assert.Equal((45, 30), (Number(change.GetProperty("before"), "actualMinutes"), Number(change.GetProperty("after"), "actualMinutes")));
        Assert.Equal((false, true), (Is(accepted, "hasWaitingChange"), Is(accepted, "canChange")));
        Assert.NotEqual(Version(proposed), Version(accepted));
        Assert.Equal("SessionChangeAccepted", Text((await HistoryAsync(r.Huda, r.Iep))[0], "kind"));

        // Then the next one can be proposed.
        await ReadAsync(TryChangeSessionAsync(r.Mohamed, complete, RecordOf(Today, 31, null, null)));
    }

    [Fact]
    public async Task Rejected_TheOldValueStays_AndSoDoesTheProposal_WithTheReason()
    {
        using Recording r = await RecordingAsync();
        JsonElement proposed = await ProposeAsync(r, 0);
        JsonElement change = ChangesIn(proposed)[0];
        foreach (string? reason in new[] { null, " ", new string('س', 2001) })
        {
            await AssertInvalidAsync(TryRejectAsync(r.Huda, proposed, change, reason), "reason");
        }

        JsonElement rejected = await ReadAsync(TryRejectAsync(r.World.Layla, proposed, change, " القيمة الأولى صحيحة. "));

        Assert.Equal(("Complete", "5", false), (Text(rejected, "status"), ResultOf(rejected, Looks), Is(rejected, "hasWaitingChange")));
        JsonElement kept = Assert.Single(ChangesIn(await ReadSessionAsync(r.Rami, proposed)));
        Assert.Equal(("Rejected", "layla", "القيمة الأولى صحيحة.", null),
            (Text(kept, "status"), NameOf(kept.GetProperty("decidedBy")), Text(kept, "rejectReason"), Text(kept, "rejectCode")));
        Assert.Equal(8, Number(kept.GetProperty("after").GetProperty("results")[0].GetProperty("result"), "score"));
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal("SessionChangeRejected", Text(line, "kind"));
        Assert.Equal([("reason", null, "القيمة الأولى صحيحة.")], ChangesOf(line));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotWaiting, TryAcceptAsync(r.Huda, proposed, change));
    }

    [Fact]
    public async Task OnlyASupervisorDecides_AndOnlyOnAChangeOfThisSession()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement proposed = await ProposeAsync(r, 0);
        JsonElement other = await CompleteAsync(r, 1);
        JsonElement change = ChangesIn(proposed)[0];

        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, sara, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryAcceptAsync(reader, proposed, change));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryRejectAsync(reader, proposed, change));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryAcceptAsync(r.World.Omar, proposed, change));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.session_changes.not_found", TryAcceptAsync(r.Huda, other, change));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.session_changes.not_found", TryRejectAsync(r.Huda, other, change));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryAcceptAsync(r.Huda, proposed, change, Version(proposed) + 1));
        await ReadAsync(TryAcceptAsync(r.World.Layla, proposed, change));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OfTwoSupervisorsWhoDecideAtOnce_TheFirstOneCounts(bool acceptFirst)
    {
        using Recording r = await RecordingAsync();
        JsonElement proposed = await ProposeAsync(r, 0);
        JsonElement change = ChangesIn(proposed)[0];
        Func<Task<HttpResponseMessage>> accept = () => TryAcceptAsync(r.Huda, proposed, change);
        Func<Task<HttpResponseMessage>> reject = () => TryRejectAsync(r.World.Layla, proposed, change);

        HttpResponseMessage[] answers = await InTurnAsync(r.World, acceptFirst ? [accept, reject] : [reject, accept]);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotWaiting, Task.FromResult(answers[1]));
        JsonElement read = await ReadSessionAsync(r.Mohamed, proposed);
        Assert.Equal(acceptFirst ? ("Accepted", "8") : ("Rejected", "5"), (Text(Assert.Single(ChangesIn(read)), "status"), ResultOf(read, Looks)));
        Assert.Equal(1, await RaisedAsync("SessionChangeDecided"));
    }

    [Fact]
    public async Task ANewResultOfAnObjectiveThatWasMasteredMeanwhile_IsNotAccepted_AndTheProposalCanBeRejected()
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await CompleteAsync(r, 0);
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(r.Mohamed, complete, Record(Percent(Own(r.Iep, Answers), 1, 2))));
        await MasterAsync(Own(r.Iep, Answers));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.session_results.mastered", TryAcceptAsync(r.Huda, complete, ChangesIn(proposed)[0]));

        JsonElement read = await ReadSessionAsync(r.Huda, complete);
        Assert.Equal(($"{Looks}:5!", true), (BoardOf(read), Is(read, "canDecide")));
        await ReadAsync(TryRejectAsync(r.Huda, complete, ChangesIn(read)[0]));
    }

    [Fact]
    public async Task TheSupervisorsAreTold_UntilItIsDecided_AndThenWhoProposedIt_InTheAppOnly()
    {
        using Recording r = await RecordingAsync();
        using HttpClient reem = await StaffAsync(r.World.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement first = await ProposeAsync(r, 0);
        JsonElement second = await ProposeAsync(r, 1);
        await DrainOutboxAsync();
        await AssertBothAsync(waiting: 2, handled: 0);
        JsonElement[] told = await ToldAsync(r.Huda, ProposedKey);
        Assert.Equal(new[] { LinkOf(first), LinkOf(second) }.Order(StringComparer.Ordinal), told.Select(t => Text(t, "link")!).Order(StringComparer.Ordinal));
        Assert.Contains("سالم", Text(told[0], "bodyAr"), StringComparison.Ordinal);
        Assert.DoesNotContain("أُدخلت", told[0].GetRawText(), StringComparison.Ordinal);

        // Another edit of the IEP decides nothing.
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "family-priorities", new { text = "النوم" }));
        await DrainOutboxAsync();
        await AssertBothAsync(waiting: 2, handled: 0);

        await ReadAsync(TryAcceptAsync(r.Huda, first, ChangesIn(first)[0]));
        await DrainOutboxAsync();
        await AssertBothAsync(waiting: 1, handled: 1);
        Assert.Equal(LinkOf(second), Text(Assert.Single(await ToldAsync(r.Huda, ProposedKey), n => IsNull(n, "handledAt")), "link"));
        Assert.Equal(LinkOf(first), Text(Assert.Single(await ToldAsync(r.Mohamed, AcceptedKey)), "link"));
        await ReadAsync(TryRejectAsync(r.Huda, second, ChangesIn(second)[0], "السبب هنا."));
        await DrainOutboxAsync();

        await AssertBothAsync(waiting: 0, handled: 2);
        JsonElement rejected = Assert.Single(await ToldAsync(r.Mohamed, RejectedKey));
        Assert.Contains("السبب هنا.", Text(rejected, "bodyAr"), StringComparison.Ordinal);
        Assert.Equal(LinkOf(second), Text(rejected, "link"));
        foreach (HttpClient other in new[] { r.Rami, r.Huda, r.World.Layla, guardian })
        {
            Assert.Empty(await ToldAsync(other, AcceptedKey));
            Assert.Empty(await ToldAsync(other, RejectedKey));
        }

        async Task AssertBothAsync(int waiting, int handled)
        {
            await AssertWaitingAsync(r.Huda, ProposedKey, waiting, handled);
            await AssertWaitingAsync(reem, ProposedKey, waiting, handled);
        }
    }

    /// <summary>The second message about the same session is told before the decision on the first one is dealt with.</summary>
    [Fact]
    public async Task ADecisionThatIsDealtWithOnlyAfterTheNextProposal_LeavesTheNewMessageWaiting()
    {
        using Recording r = await RecordingAsync();
        JsonElement proposed = await ProposeAsync(r, 0);
        await DrainOutboxAsync();
        await ReadAsync(TryRejectAsync(r.Huda, proposed, ChangesIn(proposed)[0]));
        await Factory.ExecuteAsync(
            "update shared.outbox_messages set next_attempt_utc = 'infinity' where type like '%SessionChangeDecided,%' and processed_utc is null");
        await ReadAsync(TryChangeSessionAsync(r.Mohamed, proposed, RecordOf(Today, 30, null, null)));
        await Factory.ProcessOutboxAsync();
        await AssertWaitingAsync(r.Huda, ProposedKey, waiting: 2, handled: 0);

        await Factory.ExecuteAsync("update shared.outbox_messages set next_attempt_utc = occurred_utc where processed_utc is null");
        await DrainOutboxAsync();

        await AssertWaitingAsync(r.Huda, ProposedKey, waiting: 1, handled: 1);
    }

    /// <summary>On the real date, which the school year of a move is about. Huda loses the access with it, and Reem supervises both branches.</summary>
    [Fact]
    public async Task AMoveOfTheStudent_HandlesItForTheSupervisorsWhoLoseTheAccess_AndTheDecisionForWhoKeepsIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        await CreateUserAsync(w.Ahmed, "reem", Supervisor, Riyadh, Jeddah);
        using HttpClient reem = await SignInNewUserAsync("reem", Riyadh);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        JsonElement session = (await ItemsAsync(w.Mohamed, UndatedUrl(iep, Assert.Single(SessionServices(iep)))))[0];
        await ReadAsync(TryStartAsync(w.Mohamed, session));
        await ReadAsync(TrySignSessionAsync(w.Mohamed, session, RecordOf(InDays(0), 45, null, null, Score(Own(iep, "Counts to ten"), 5))));
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(w.Mohamed, session, RecordOf(InDays(0), 30, null, null)));
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, ProposedKey, waiting: 1, handled: 0);

        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, ProposedKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(reem, ProposedKey, waiting: 1, handled: 0);

        await ReadAsync(TryAcceptAsync(w.Omar, session, ChangesIn(proposed)[0]));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ProposedKey, waiting: 0, handled: 1);

        // Mohamed no longer works with the student, and the link would lead him nowhere.
        Assert.Empty(await ToldAsync(w.Mohamed, AcceptedKey));
    }

    [Fact]
    public async Task WhatWasDecidedBeforeTheMessageGoesOut_IsNotTold()
    {
        using Recording r = await RecordingAsync();
        JsonElement proposed = await ProposeAsync(r, 0);
        await ReadAsync(TryAcceptAsync(r.Huda, proposed, ChangesIn(proposed)[0]));
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(r.Huda, ProposedKey));
        Assert.Single(await ToldAsync(r.Mohamed, AcceptedKey));
    }

    /// <summary>The page of the session in the web.</summary>
    private static string LinkOf(JsonElement session) => $"/iep/sessions/{Id(session)}";
}
