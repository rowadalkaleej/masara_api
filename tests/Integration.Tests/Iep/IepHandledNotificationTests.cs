using System.Text.Json;
using BuildingBlocks.Events;
using Iep.Contracts.Ieps;
using Integration.Tests.Diagnosis;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 79: what somebody was asked to do on an IEP is handled for everyone who was told, once it is done. Huda and
/// Reem are Supervisors in Riyadh, and Mohamed writes the Pending objectives.</summary>
public sealed class IepHandledNotificationTests(ApiFactory factory) : IepTestBase(factory)
{
    private const string SentKey = "iep.pending_objective_sent";
    private const string RejectedKey = "iep.pending_objective_rejected";
    private const string ReassignKey = "iep.objectives_to_reassign";
    private const string NearKey = "iep.activation_near";

    [Fact]
    public async Task APendingObjective_IsHandledForEverySupervisor_OnceItIsApprovedRejectedOrWithdrawn_AndTheOthersStillWait()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"], Words(new { en = "First" })));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"], Words(new { en = "Second" })));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry WORDS"], Words(new { en = "Third" })));
        await DrainOutboxAsync();

        // Another edit of the IEP, or another wording, decides nothing.
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم" }));
        await ReadAsync(TryRewordAsync(w.Mohamed, iep, Own(iep, "Third"), Words(new { en = "Third, in other words" })));
        await AssertBothAsync(waiting: 3, handled: 0);

        await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep, "First")));
        await AssertBothAsync(waiting: 2, handled: 1);

        await ReadAsync(TryRejectObjectiveAsync(w.Layla, iep, Own(iep, "Second")));
        await AssertBothAsync(waiting: 1, handled: 2);

        await ReadAsync(TryRemoveAsync(w.Mohamed, iep, Own(iep, "Third")));
        await AssertBothAsync(waiting: 0, handled: 3);

        async Task AssertBothAsync(int waiting, int handled)
        {
            await DrainOutboxAsync();
            await AssertWaitingAsync(w.Huda, SentKey, waiting, handled);
            await AssertWaitingAsync(reem, SentKey, waiting, handled);
        }
    }

    [Fact]
    public async Task ARejection_IsHandledForTheAuthor_OnceItIsSentAgainOrWithdrawn_AndTheSupervisorsWaitAnew()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"], Words(new { en = "First" })));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"], Words(new { en = "Second" })));
        JsonElement first = Own(iep, "First");
        await DrainOutboxAsync();
        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, first));
        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep, "Second")));
        await AssertAsync(author: (2, 0), supervisor: (0, 2));

        // Changing its values does not send it again.
        await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, first, v => v["target"] = 7));
        await AssertAsync(author: (2, 0), supervisor: (0, 2));

        await ReadAsync(TryRewordAsync(w.Mohamed, iep, first, Words(new { en = "First" })));
        await AssertAsync(author: (1, 1), supervisor: (1, 2));

        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, first));
        await AssertAsync(author: (2, 1), supervisor: (0, 3));

        // A Supervisor can send it again too.
        await ReadAsync(TryRewordAsync(w.Huda, iep, first, Words(new { en = "First" })));
        await AssertAsync(author: (1, 2), supervisor: (0, 3));

        await ReadAsync(TryRemoveAsync(w.Mohamed, iep, Own(iep, "Second")));
        await AssertAsync(author: (0, 3), supervisor: (0, 3));

        async Task AssertAsync((int Waiting, int Handled) author, (int Waiting, int Handled) supervisor)
        {
            await DrainOutboxAsync();
            await AssertWaitingAsync(w.Mohamed, RejectedKey, author.Waiting, author.Handled);
            await AssertWaitingAsync(w.Huda, SentKey, supervisor.Waiting, supervisor.Handled);
        }
    }

    [Fact]
    public async Task AnEditThatIsDealtWithOnlyAfterTheObjectiveWasSentAgain_LeavesTheNewNotificationWaiting()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await DrainOutboxAsync();
        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep)));
        await PutOffAsync("IepEdited");
        await ReadAsync(TryRewordAsync(w.Mohamed, iep, Own(iep)));
        await Factory.ProcessOutboxAsync();
        await AssertWaitingAsync(w.Huda, SentKey, waiting: 1, handled: 1);
        await AssertWaitingAsync(w.Mohamed, RejectedKey, waiting: 0, handled: 0);

        await MakeDueAsync("IepEdited");
        await DrainOutboxAsync();

        await AssertWaitingAsync(w.Huda, SentKey, waiting: 1, handled: 1);
    }

    [Fact]
    public async Task WhatIsToldOnlyAfterItWasDone_IsNotTold()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);

        // Sent, rejected and sent again before the first message goes out: only the second one does.
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await PutOffAsync("PendingObjectiveSent");
        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep)));
        await PutOffAsync("PendingObjectiveRejected");
        await ReadAsync(TryRewordAsync(w.Mohamed, iep, Own(iep)));
        await Factory.ProcessOutboxAsync();
        await AssertWaitingAsync(w.Huda, SentKey, waiting: 1, handled: 0);
        await MakeDueAsync("PendingObjectiveSent");
        await Factory.ProcessOutboxAsync();
        await AssertWaitingAsync(w.Huda, SentKey, waiting: 1, handled: 0);

        // The first rejection is told late too, when there is a second one.
        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep), "السبب الثاني."));
        await Factory.ExecuteAsync("update shared.outbox_messages set next_attempt_utc = occurred_utc where processed_utc is null");
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Mohamed, RejectedKey, waiting: 1, handled: 0);
        Assert.Contains("السبب الثاني.", Text(Assert.Single(await ToldAsync(w.Mohamed, RejectedKey)), "bodyAr"), StringComparison.Ordinal);

        // Approved before anybody was told.
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"], Words(new { en = "Second" })));
        await PutOffAsync("PendingObjectiveSent");
        await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep, "Second")));
        await Factory.ProcessOutboxAsync();
        await MakeDueAsync("PendingObjectiveSent");
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, SentKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task AMoveOfTheStudent_HandlesItForTheSupervisorsWhoLoseTheAccess_AndTheDecisionForWhoKeepsIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        await CreateUserAsync(w.Ahmed, "reem", Supervisor, Riyadh, Jeddah);
        using HttpClient reem = await SignInNewUserAsync("reem", Riyadh);
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, SentKey, waiting: 1, handled: 0);
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, SentKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(reem, SentKey, waiting: 1, handled: 0);

        await ReadAsync(TryApproveObjectiveAsync(w.Omar, iep, Own(iep)));
        await DrainOutboxAsync();

        await AssertWaitingAsync(reem, SentKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task ObjectivesToReassign_AreHandledWithTheLastOneOfThoseWhoLeft_OrWhenTheyAreBack()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        await ObjectiveAsync(w, "SAYS", goal, [w.Entries.Words]);
        await ObjectiveAsync(w, "CALLS", goal, [w.Entries.Name]);
        JsonElement iep = await DraftAsync(w);

        // Mohamed is responsible for all three.
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await AssertReemAsync(waiting: 1, handled: 0);
        await ReadAsync(TryGiveToAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), ramiId));
        await ReadAsync(TryRemoveAsync(w.Huda, iep, ObjectiveNamed(iep, "CALLS")));
        await AssertReemAsync(waiting: 1, handled: 0);

        // Rami, who has LOOKS now, leaves too. When Mohamed is back, that one still waits.
        await RemoveMemberAsync(w.Huda, w.Student, ramiId);
        await AssertReemAsync(waiting: 2, handled: 0);
        await AddMemberAsync(w.Huda, w.Student, w.MohamedId);
        await AssertReemAsync(waiting: 2, handled: 0);
        await AddMemberAsync(w.Huda, w.Student, ramiId);
        await AssertReemAsync(waiting: 0, handled: 2);

        // Leaving again is told again, and a stopped objective is not worked on any more.
        await SetStatusAsync(Id(iep), "Active");
        await RemoveMemberAsync(w.Huda, w.Student, ramiId);
        await AssertReemAsync(waiting: 1, handled: 2);
        await ReadAsync(TryStopAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS")));
        await AssertReemAsync(waiting: 0, handled: 3);

        // Given to somebody else.
        await AddMemberAsync(w.Huda, w.Student, ramiId);
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await AssertReemAsync(waiting: 1, handled: 3);
        await ReadAsync(TryGiveToAsync(w.Huda, iep, ObjectiveNamed(iep, "SAYS"), ramiId));
        await AssertReemAsync(waiting: 0, handled: 4);

        async Task AssertReemAsync(int waiting, int handled)
        {
            await DrainOutboxAsync();
            await AssertWaitingAsync(reem, ReassignKey, waiting, handled);
        }
    }

    [Fact]
    public async Task AReturnThatIsDealtWithOnlyAfterTheyLeftAgain_LeavesTheObjectivesWaiting()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        await DraftAsync(w);
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await DrainOutboxAsync();
        await AddMemberAsync(w.Huda, w.Student, w.MohamedId);
        await PutOffAsync("SupervisorWorkChanged");
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await Factory.ProcessOutboxAsync();

        await MakeDueAsync("SupervisorWorkChanged");
        await DrainOutboxAsync();

        // Nobody has done anything for the objective, so neither message is handled.
        await AssertWaitingAsync(reem, ReassignKey, waiting: 2, handled: 0);
    }

    [Fact]
    public async Task ADraft_IsHandledForEverySupervisor_OnceItIsActivated()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, DraftCreatedKey, waiting: 1, handled: 0);

        // Three days before the "activate by" date. Every edit until then left the Draft waiting.
        MoveTo(11, 10);
        await RunJobAsync("iep.activation-reminders");
        await AssertLaterAsync(created: (1, 0), near: (1, 0));

        using HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        await ReadAsync(TryActivateAsync(huda, iep, InDays(100)));
        await DrainOutboxAsync();

        await AssertLaterAsync(created: (0, 1), near: (0, 1));
        await AssertWaitingAsync(huda, NearKey, waiting: 0, handled: 1);

        async Task AssertLaterAsync((int Waiting, int Handled) created, (int Waiting, int Handled) near)
        {
            using HttpClient later = await Factory.SignInAsync("reem@masara.test", NewPassword, Riyadh);
            await AssertWaitingAsync(later, DraftCreatedKey, created.Waiting, created.Handled);
            await AssertWaitingAsync(later, NearKey, near.Waiting, near.Handled);
        }
    }

    [Fact]
    public async Task ADraftThatIsToldOfOnlyAfterItWasActivated_IsNotTold()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();

        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await Assert.Single(scope.ServiceProvider.GetServices<IIntegrationEventHandler<IepDraftCreated>>()).HandleAsync(
                new IepDraftCreated(Guid.CreateVersion7(), Factory.Clock.GetUtcNow(), Id(iep), w.Student, await HudaIdAsync()), CancellationToken.None);
        }

        await AssertWaitingAsync(reem, DraftCreatedKey, waiting: 0, handled: 1);
    }

    /// <summary>As when handling the event failed: it waits, and those after it go first.</summary>
    private Task PutOffAsync(string @event) => SetNextAttemptAsync(@event, "'infinity'");

    private Task MakeDueAsync(string @event) => SetNextAttemptAsync(@event, "occurred_utc");

    private async Task SetNextAttemptAsync(string @event, string to) =>
        Assert.Equal(1, await Factory.ExecuteAsync(
            $"update shared.outbox_messages set next_attempt_utc = {to} where processed_utc is null and type like '%.{@event},%'"));
}
