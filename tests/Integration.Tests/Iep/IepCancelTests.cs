using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 83: a Draft or an Active IEP is cancelled, and a new Draft is made after that.</summary>
public sealed class IepCancelTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string DraftExists = "iep.new_draft.draft_exists";
    private const string InUse = "iep.new_draft.diagnosis_in_use";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASupervisorCancelsADraftOrAnActiveIep_WithAReason_AndTheSystemRejectsWhatWaits(bool isActive)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = isActive ? await ActivateAsync(w, iep) : iep;
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));

        // The Supervisors are told before the cancel: of one that waits no more they would not be.
        await DrainOutboxAsync();
        foreach (string? none in new[] { null, "", "  " })
        {
            await AssertInvalidAsync(TryCancelIepAsync(w.Huda, iep, none), "reason");
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryCancelIepAsync(w.Huda, iep, version: Version(iep) + 1));

        JsonElement read = await ReadAsync(TryCancelIepAsync(w.Huda, iep, " انتقل إلى مدرسة أخرى. ", Version(iep)));

        JsonElement ended = read.GetProperty("ended");
        Assert.Equal(("Cancelled", "Cancelled", "huda", "انتقل إلى مدرسة أخرى."),
            (Text(read, "status"), Text(ended, "how"), NameOf(ended.GetProperty("by")), Text(ended, "reason")));
        Assert.Equal(isActive, !IsNull(read, "startDate"));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep)).Single(l => Text(l, "kind") == "Cancelled");
        Assert.Equal("huda", NameOf(line.GetProperty("by")));
        Assert.Equal([("status", isActive ? "Active" : "Draft", "Cancelled"), ("reason", null, "انتقل إلى مدرسة أخرى.")], ChangesOf(line));

        // The Supervisor cancelled the IEP, and decided nothing about the objective.
        JsonElement own = Own(read).GetProperty("ownText");
        Assert.Equal(("Rejected", "IepEnded", true), (Text(own, "state"), Text(own, "rejectCode"), IsNull(own, "decidedBy")));
        Assert.True(IsNull((await HistoryAsync(w.Mohamed, iep)).Single(l => Text(l, "kind") == "PendingObjectiveRejected"), "by"));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Mohamed, "iep.pending_objective_rejected"));
        await AssertWaitingAsync(w.Huda, "iep.pending_objective_sent", waiting: 0, handled: 1);

        string raised = await Factory.ScalarAsync<string>("select content::text from shared.outbox_messages where type like 'Iep.Contracts.Ieps.IepEnded,%'");
        Assert.Contains("Cancelled", raised, StringComparison.Ordinal);
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryCancelIepAsync(w.Huda, iep));
    }

    [Fact]
    public async Task WhatAskedForTheActivation_IsHandled_OnceTheDraftIsCancelled()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await DraftAsync(w);
        MoveTo(11, 10);
        await RunJobAsync("iep.activation-reminders");
        await AssertReemAsync(waiting: 1, handled: 0);

        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryCancelIepAsync(huda, iep));
        await DrainOutboxAsync();

        await AssertReemAsync(waiting: 0, handled: 1);

        async Task AssertReemAsync(int waiting, int handled)
        {
            using HttpClient later = await LaterAsync("reem");
            await AssertWaitingAsync(later, DraftCreatedKey, waiting, handled);
            await AssertWaitingAsync(later, "iep.activation_near", waiting, handled);
        }
    }

    [Fact]
    public async Task ObjectivesToReassign_AndTheNotice_AreHandled_OnceAnActiveIepIsCancelled()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, await DraftAsync(w)), InDays(10)));
        await RunJobAsync("iep.end-notices");
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await DrainOutboxAsync();
        await AssertReemAsync(waiting: 1, handled: 0);

        await ReadAsync(TryCancelIepAsync(w.Huda, iep));
        await DrainOutboxAsync();

        await AssertReemAsync(waiting: 0, handled: 1);

        async Task AssertReemAsync(int waiting, int handled)
        {
            await AssertWaitingAsync(reem, "iep.objectives_to_reassign", waiting, handled);
            await AssertWaitingAsync(reem, "iep.notice_started", waiting, handled);
        }
    }

    [Fact]
    public async Task AfterACancelledDraft_ASupervisorHasANewOneMade_FromTheSameDiagnosis()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        JsonElement first = await DraftAsync(w);
        JsonElement refused = await ReadAsync(TryMakeDraftAsync(w.Huda, w.Student), HttpStatusCode.Conflict);
        Assert.Equal((DraftExists, Id(first)), (Text(refused, "code"), refused.GetProperty("draftIepId").GetGuid()));
        Assert.Equal([false], await OfferedAsync(w.Huda, w.Student));
        await ReadAsync(TryCancelIepAsync(w.Huda, first));

        // The list offers it to who may, and to nobody else.
        Assert.Equal([true], await OfferedAsync(w.Huda, w.Student));
        Assert.Equal([false], await OfferedAsync(w.Mohamed, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryMakeDraftAsync(w.Mohamed, w.Student));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryMakeDraftAsync(w.Omar, w.Student));

        HttpResponseMessage answer = await TryMakeDraftAsync(w.Huda, w.Student);

        JsonElement made = await ReadAsync(Task.FromResult(answer), HttpStatusCode.Created);
        Assert.Equal((IepUrl(Id(made)), $"\"{Version(made)}\""), (answer.Headers.Location!.ToString(), answer.Headers.ETag!.Tag));
        Assert.NotEqual(Id(first), Id(made));
        Assert.Equal(("Draft", w.Diagnosis, Text(first, "activateBy")),
            (Text(made, "status"), made.GetProperty("educationalDiagnosisId").GetGuid(), Text(made, "activateBy")));
        Assert.Equal(Uncovered(first), Uncovered(made));
        Assert.Equal(["Entry EYE"], Points(ObjectiveNamed(made, "LOOKS")));
        JsonElement line = Assert.Single(await HistoryAsync(w.Huda, made));
        Assert.Equal(("Created", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("Draft", false), ("Cancelled", false)],
            (await ListIepsAsync(w.Huda, w.Student)).Select(i => (Text(i, "status"), Is(i, "canMakeNewDraft"))));

        // The other Supervisors are told of it, as of the first one.
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, DraftCreatedKey, waiting: 1, handled: 1);
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftExists, TryMakeDraftAsync(w.Layla, w.Student));
    }

    [Fact]
    public async Task ANewDraft_NeedsADiagnosisThatGaveNoOtherIep_AndAnActiveOneFromAnEarlierDiagnosisIsNotInTheWay()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement active = await ActivateAsync(w, await DraftAsync(w));
        await AssertRefusedAsync(HttpStatusCode.Conflict, InUse, TryMakeDraftAsync(w.Huda, w.Student));
        Assert.Equal([false], await OfferedAsync(w.Huda, w.Student));

        // The Draft of a re-diagnosis, beside the Active one.
        Guid again = await StartAsync(w.Huda, w.Student);
        await ApproveAgainAsync(w.Huda, again, w.World.Catalog.Developmental);
        await DrainOutboxAsync();
        await ReadAsync(TryCancelIepAsync(w.Huda, (await ListIepsAsync(w.Huda, w.Student))[0]));
        Assert.Equal([true, false], await OfferedAsync(w.Huda, w.Student));
        JsonElement made = await ReadAsync(TryMakeDraftAsync(w.Huda, w.Student), HttpStatusCode.Created);
        Assert.Equal(again, made.GetProperty("educationalDiagnosisId").GetGuid());
        Assert.Equal("Active", Text(await GetAsync(w.Huda, IepUrl(Id(active))), "status"));

        // The last diagnosis counts, also when an earlier one said Eligible.
        await ReadAsync(TryCancelIepAsync(w.Huda, made));
        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental, "NotEligible");
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.new_draft.no_eligible_diagnosis", TryMakeDraftAsync(w.Huda, w.Student));
        Assert.DoesNotContain(true, await OfferedAsync(w.Huda, w.Student));
    }

    [Fact]
    public async Task AStudentWhoLeft_GetsNoNewDraft()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ReadAsync(TryCancelIepAsync(w.Huda, await DraftAsync(w)));
        await WithdrawAsync(w.Ahmed, w.Student);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.new_draft.student_left", TryMakeDraftAsync(w.Huda, w.Student));
        Assert.Equal([false], await OfferedAsync(w.Huda, w.Student));
    }

    [Fact]
    public async Task TwoNewDraftsAtOnce_MakeOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ReadAsync(TryCancelIepAsync(w.Huda, await DraftAsync(w)));

        HttpResponseMessage[] answers = await InTurnAsync(w, () => TryMakeDraftAsync(w.Huda, w.Student), () => TryMakeDraftAsync(w.Layla, w.Student));

        await ReadAsync(Task.FromResult(answers[0]), HttpStatusCode.Created);
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftExists, Task.FromResult(answers[1]));
        Assert.Equal(["Draft", "Cancelled"], (await ListIepsAsync(w.Huda, w.Student)).Select(i => Text(i, "status")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACancelAndAnActivationAtOnce_LeaveOneCancelledIep(bool cancelFirst)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        Func<Task<HttpResponseMessage>> cancel = () => TryCancelIepAsync(w.Layla, iep);
        Func<Task<HttpResponseMessage>> activate = () => TryActivateAsync(w.Huda, iep, InDays(100));

        HttpResponseMessage[] answers = await InTurnAsync(w, cancelFirst ? [cancel, activate] : [activate, cancel]);

        // An Active IEP is cancelled too, but a cancelled one is not activated.
        await ReadAsync(Task.FromResult(answers[0]));
        if (cancelFirst)
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, Task.FromResult(answers[1]));
        }
        else
        {
            await ReadAsync(Task.FromResult(answers[1]));
        }

        JsonElement read = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal(("Cancelled", cancelFirst), (Text(read, "status"), IsNull(read, "startDate")));
        Assert.Equal(cancelFirst ? 0 : 1, await RaisedAsync("IepActivated"));
    }

    private Task<HttpResponseMessage[]> InTurnAsync(SectionWorld w, params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))], requests);

    private static Task<HttpResponseMessage> TryMakeDraftAsync(HttpClient client, Guid student) => client.PostAsync(TestApi.Url(IepsOf(student)), null);

    /// <summary>Whether the list offers a new Draft, for each IEP, the newest first.</summary>
    private static async Task<IReadOnlyList<bool>> OfferedAsync(HttpClient client, Guid student) =>
        [.. (await ListIepsAsync(client, student)).Select(i => Is(i, "canMakeNewDraft"))];
}
