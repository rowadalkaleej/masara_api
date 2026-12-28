using System.Net;
using System.Text.Json;
using BuildingBlocks;
using Integration.Tests.Diagnosis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 91: what the end of an IEP does to its sessions and to the changes that wait, and what a reopening gives back.</summary>
public sealed class SessionsAtTheEndTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string UnfinishedCode = "iep.completion.unfinished_sessions";
    private const string WaitingCode = "iep.completion.waiting";
    private const string ProposedKey = "iep.session_change_proposed";
    private const string RejectedKey = "iep.session_change_rejected";

    [Fact]
    public async Task WhenItEndsByItself_ThePlannedOnesAreNotHeld_TheOthersUnfinished_AndWhatWaitsIsRejected()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        JsonElement proposed = await ProposeAsync(r, 1);
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[3]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[3], Record(), finishLater: true));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[2]));
        await DrainOutboxAsync();

        // The day after the grace period.
        MoveToDate("2030-02-05", 1);
        await RunCompletionsAsync();

        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        JsonElement[] sessions = await SessionsOfAsync(mohamed, r.Iep, r.Service);
        Assert.Equal([("NotHeld", false), ("Complete", false), ("Draft", true), ("Incomplete", true)], sessions.Select(s => (Text(s, "status"), Is(s, "isUnfinished"))));

        // It stays on its day, as one that was not held. Nobody did it.
        JsonElement why = sessions[0].GetProperty("notHeld");
        Assert.Equal((Wednesday, "IepEnded", true), (Text(sessions[0], "plannedDate"), Text(why, "reason"), IsNull(why, "by")));
        Assert.InRange(why.GetProperty("at").GetDateTimeOffset(), InRiyadh.AddMinutes(-5), InRiyadh);
        Assert.False(Is(sessions[0], "needsRecording"));
        Assert.True(IsNull(await ReadSessionAsync(mohamed, r.Sessions[2]), "runningSince"));
        Assert.All(sessions, s => Assert.False(Is(s, "canStart") || Is(s, "canRecord") || Is(s, "canPropose") || Is(s, "canSetBack") || Is(s, "canMarkNotHeld")));

        // The old value stays, and the reason of the rejection is a code.
        JsonElement read = await ReadSessionAsync(huda, proposed);
        JsonElement change = Assert.Single(ChangesIn(read));
        Assert.Equal(("5", "Rejected", "IepEnded"), (ResultOf(read, Looks), Text(change, "status"), Text(change, "rejectCode")));
        Assert.True(IsNull(change, "rejectReason") && IsNull(change, "decidedBy") && !IsNull(change, "decidedAt"));
        Assert.Contains("The IEP ended", Text(Assert.Single(await ToldAsync(mohamed, RejectedKey)), "bodyEn"), StringComparison.Ordinal);
        await AssertWaitingAsync(huda, ProposedKey, waiting: 0, handled: 1);

        // One number for all of them, and a line by nobody for the change. The third is that of the final report.
        JsonElement[] lines = (await HistoryAsync(huda, r.Iep))[..3];
        Assert.Contains(("sessionsNotHeld", null, "1"), ChangesOf(lines.Single(l => Text(l, "kind") == "Completed")));
        JsonElement rejected = lines.Single(l => Text(l, "kind") == "SessionChangeRejected");
        Assert.True(IsNull(rejected, "by"));
        Assert.Equal([("reasonCode", null, "IepEnded")], ChangesOf(rejected));
    }

    [Fact]
    public async Task CompletedByHand_AWaitingChangeIsDecidedFirst_AndTheUnfinishedSessionsAreListed_UntilTheSupervisorEndsItAnyway()
    {
        using Recording r = await RecordingAsync();
        JsonElement proposed = await ProposeAsync(r, 0);
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[2]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[2], RecordOf(Today, 45, "SECRET-NOTE", null, Score(Own(r.Iep, Looks), 7))));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[1], Record(), finishLater: true));

        // Ending it anyway is about the sessions, not about what waits for a decision.
        foreach (bool endAnyway in new[] { false, true })
        {
            JsonElement refused = await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep, endAnyway), HttpStatusCode.Conflict);
            Assert.Equal(WaitingCode, Text(refused, "code"));
            JsonElement waiting = Assert.Single(refused.GetProperty("waiting").EnumerateArray().ToArray());
            Assert.Equal(("SessionChange", Id(ChangesIn(proposed)[0]), "Entry SPEECH", Id(proposed), 1), (Text(waiting, "kind"), Id(waiting),
                Text(waiting.GetProperty("name"), "en"), waiting.GetProperty("sessionId").GetGuid(), Number(waiting, "sessionNumber")));
        }

        await ReadAsync(TryAcceptAsync(r.Huda, proposed, ChangesIn(proposed)[0]));
        foreach (Task<HttpResponseMessage> request in new[] { TryCompleteAsync(r.Huda, r.Iep), TryEndAnywayAsync(r.Huda, r.Iep, endAnyway: false) })
        {
            JsonElement refused = await ReadAsync(request, HttpStatusCode.Conflict);
            Assert.Equal(UnfinishedCode, Text(refused, "code"));
            Assert.Equal([("DraftSession", Id(r.Sessions[2]), 3), ("IncompleteSession", Id(r.Sessions[1]), 2)],
                refused.GetProperty("unfinished").EnumerateArray().Select(x => (Text(x, "kind"), Id(x), Number(x, "sessionNumber") ?? 0)));

            // Of a Draft nothing more is told, also not to who could read it.
            Assert.DoesNotContain("SECRET", refused.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Equal("Active", Text(await OnlyIepAsync(r.Huda, r.World.Student), "status"));
        JsonElement ended = await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));

        Assert.Equal("Completed", Text(ended.GetProperty("iep"), "status"));
        Assert.Equal("1:Complete 2:Incomplete 3:Draft 4:NotHeld", await LineOfAsync(r.Huda, r.Iep, r.Service));
    }

    [Fact]
    public async Task WhereItStandsInTime_NamesWhatWaitsAndTheUnfinishedSessions_ToEveryReader()
    {
        using Recording r = await RecordingAsync();
        await ProposeAsync(r, 0);
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));

        // Its notice period is on: it ends within two weeks.
        JsonElement ending = (await OnlyIepAsync(r.Rami, r.World.Student)).GetProperty("ending");

        string?[] kinds = [.. ending.GetProperty("unfinished").EnumerateArray().Select(x => Text(x, "kind"))];
        Assert.Contains("SessionChange", kinds);
        Assert.Contains("DraftSession", kinds);
    }

    [Fact]
    public async Task ActivatingTheNextIep_SaysWhatBecomesOfTheSessionsOfTheCurrentOne_AndDoesIt()
    {
        using Recording r = await RecordingAsync();
        JsonElement proposed = await ProposeAsync(r, 0);
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        JsonElement next = await PrepareNextAsync(r.Huda, r.Iep);
        next = await ReadAsync(TryPostAsync(r.Huda, next, "carry-over", new { objectiveIds = new[] { Id(Own(r.Iep, Looks)) } }));

        JsonElement ends = (await ActivationAsync(r.Huda, next)).GetProperty("ends");

        Assert.Equal(["SessionChange"], ends.GetProperty("rejected").EnumerateArray().Select(x => Text(x, "kind")));
        Assert.Contains(("DraftSession", 2), ends.GetProperty("unfinished").EnumerateArray().Select(x => (Text(x, "kind"), Number(x, "sessionNumber") ?? 0)));
        await ReadAsync(TryActivateNextAsync(r.Huda, next, Id(r.Iep), "2030-03-01"));
        Assert.Equal("1:Complete 2:Draft 3:NotHeld 4:NotHeld", await LineOfAsync(r.Huda, r.Iep, r.Service));
        Assert.Equal("Rejected", Text(ChangesIn(await ReadSessionAsync(r.Huda, proposed))[0], "status"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProposal_AndTheEndAtOnce_LeaveNothingThatWaits(bool proposalFirst)
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await CompleteAsync(r, 0);
        Func<Task<HttpResponseMessage>> propose = () => TryChangeSessionAsync(r.Mohamed, complete, RecordOf(Today, 30, null, null));
        Func<Task<HttpResponseMessage>> cancel = () => TryCancelIepAsync(r.Huda, r.Iep);

        HttpResponseMessage[] answers = await InTurnAsync(r.World, proposalFirst ? [propose, cancel] : [cancel, propose]);

        await ReadAsync(Task.FromResult(answers[0]));
        if (proposalFirst)
        {
            await ReadAsync(Task.FromResult(answers[1]));
        }
        else
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, Task.FromResult(answers[1]));
        }

        JsonElement read = await ReadSessionAsync(r.Huda, complete);
        Assert.False(Is(read, "hasWaitingChange"));
        Assert.Equal(proposalFirst ? ["Rejected"] : [], ChangesIn(read).Select(c => Text(c, "status")));
    }

    [Fact]
    public async Task OnceItEnded_EveryStepIsRefused_ForWhoCouldTakeItBefore()
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await CompleteAsync(r, 0);
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda, r.World.Layla })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryNotHeldAsync(client, r.Sessions[2]));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TrySetBackAsync(client, r.Sessions[1]));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TrySetBackAsync(client, r.Sessions[2]));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryChangeSessionAsync(client, complete, RecordOf(Today, 30, null, null)));
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TrySubstituteAsync(r.Huda, r.Sessions[2], r.RamiId));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryNotHeldAsync(r.Rami, r.Sessions[2]));
    }

    [Fact]
    public async Task Reopened_WhatTheEndTookIsPlannedAgain_WhatSomebodyMarkedStays_AndTheUnfinishedOnesGoOn()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (4, Thursday));
        await ReadAsync(TryChangeSessionAsync(r.Mohamed, await CompleteAsync(r, 0), RecordOf(Today, 30, null, null)));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1], "SchoolClosed"));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[2]));
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[3], r.RamiId));
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        Assert.Equal($"1:Complete 2:NotHeld 3:Draft 4@{Thursday}:NotHeld", await LineOfAsync(r.Huda, r.Iep, r.Service));

        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End));

        Assert.Equal($"1:Complete 2:NotHeld 3:Draft 4@{Thursday}", await LineOfAsync(r.Huda, r.Iep, r.Service));
        JsonElement[] sessions = await SessionsOfAsync(r.Rami, r.Iep, r.Service);
        Assert.Equal("SchoolClosed", Text(sessions[1].GetProperty("notHeld"), "reason"));
        Assert.Equal((true, r.RamiId, true), (IsNull(sessions[3], "notHeld"), Id(sessions[3].GetProperty("substitute")), Is(sessions[3], "canStart")));
        Assert.All(sessions, s => Assert.False(Is(s, "isUnfinished")));

        // The rejected change stays so, and can be proposed again. The Draft is signed.
        JsonElement first = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        Assert.Equal(("Rejected", true), (Text(Assert.Single(ChangesIn(first)), "status"), Is(first, "canPropose")));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[2], Record(Score(Own(r.Iep, Looks), 4))));
        await ReadAsync(TrySetBackAsync(r.Mohamed, r.Sessions[1]));
    }

    [Fact]
    public async Task Reopened_ThoseThatComeBackObeyTheTotal_AndThoseNotHeldCountInIt()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (3, Wednesday), (4, Thursday));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));

        // One week is two sessions: the one that was Not held is one of them, so only one of the three others stays.
        JsonElement refused = await ReadAsync(TryReopenAsync(r.Huda, r.Iep, NextSunday), HttpStatusCode.Conflict);
        Assert.Equal(RemovesDays, Text(refused, "code"));
        Assert.Equal([Thursday], DaysOf(refused));
        Assert.Equal($"1:NotHeld 2:NotHeld 3@{Wednesday}:NotHeld 4@{Thursday}:NotHeld", await LineOfAsync(r.Huda, r.Iep, r.Service));

        await ReadAsync(TryPostAsync(r.Huda, r.Iep, "reopen", new { reason = "عاد الطالب.", endDate = NextSunday, confirmedDays = DaysOf(refused) }));

        Assert.Equal($"1:NotHeld 2@{Wednesday}", await LineOfAsync(r.Huda, r.Iep, r.Service));
    }

    /// <summary>What was there before the migration: an IEP had ended, and its sessions had stayed as they were.</summary>
    [Fact]
    public async Task TheSessionsOfAnIepThatHadEndedBefore_AreBroughtToTheSame()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TrySetBackAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));

        // On the shared database, where the people are. Whatever happens, it ends with the schema of now.
        await using (AsyncServiceScope services = Factory.Services.CreateAsyncScope())
        {
            DbContext iep = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType)).Single(c => c.Model.GetDefaultSchema() == "iep");
            try
            {
                await iep.GetService<IMigrator>().MigrateAsync("20261227104629_SessionRecords");
                Assert.Equal(3, await Factory.ScalarAsync<long>("select count(*) from iep.iep_sessions where \"Status\" = 'Planned'"));
                await Factory.ExecuteAsync("update iep.iep_sessions set \"RunningSince\" = now() where \"Status\" = 'Draft'");
            }
            finally
            {
                await iep.Database.MigrateAsync();
            }
        }

        JsonElement[] sessions = await SessionsOfAsync(r.Huda, r.Iep, r.Service);
        Assert.Equal(["Draft", "NotHeld", "NotHeld", "NotHeld"], sessions.Select(s => Text(s, "status")));
        string endedAt = (await OnlyIepAsync(r.Huda, r.World.Student)).GetProperty("ended").GetProperty("at").GetRawText();
        Assert.All(sessions[1..], s => Assert.Equal(("IepEnded", endedAt), (Text(s.GetProperty("notHeld"), "reason"), s.GetProperty("notHeld").GetProperty("at").GetRawText())));
        Assert.True(IsNull(await ReadSessionAsync(r.Mohamed, r.Sessions[0]), "runningSince"));
        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End));
        Assert.Equal("1:Draft 2 3 4", await LineOfAsync(r.Huda, r.Iep, r.Service));
    }
}
