using System.Net;
using System.Text.Json;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Iep.Contracts.Schedules;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 93: two who plan at the same moment. The second one waits for the first, and decides on what that one left.</summary>
public sealed class ClassScheduleAtOnceTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task OfTwoWhoFillTheLastMinutesOfATeacher_OneIsRefused()
    {
        using Planned p = await PlannedAsync();
        (_, _, Guid other) = await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await SetLengthAsync(p.Huda, 60);

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(
            () => TryPlaceAsync(p.Huda, p.Service, Wednesday), () => TryPlaceAsync(p.Layla, other, Wednesday));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(TeacherFull, Task.FromResult(answers[1]));
        Assert.Equal((1, 45, false), DayOf(await ScheduleAsync(p.Huda), p.MohamedId, Wednesday));
    }

    [Fact]
    public async Task OfADateFromTheIepAndAPlaceHere_TheSecondFindsTheDayFull()
    {
        using Planned p = await PlannedAsync();
        (_, _, Guid other) = await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await SetLengthAsync(p.Huda, 60);
        JsonElement session = (await SessionsOfAsync(p.Huda, p.Iep, p.Speech))[0];

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(
            () => TryPlanAsync(p.Huda, session, Wednesday), () => TryPlaceAsync(p.Layla, other, Wednesday));
        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(TeacherFull, Task.FromResult(answers[1]));

        answers = await InTurnInTheBranchAsync(() => TryPlaceAsync(p.Layla, other, Thursday), () => TryPlanAsync(p.Huda, session, Thursday));
        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(TeacherFull, Task.FromResult(answers[1]));
        Assert.Equal([(1, Wednesday), (1, Thursday)], ItemsOfWeek(await ScheduleAsync(p.Huda)).Select(i => (NumberIn(i), Text(i, "day"))));
    }

    [Fact]
    public async Task TheSameSession_IsNeverPlacedAndDatedAtOnce()
    {
        using Planned p = await PlannedAsync();
        JsonElement[] sessions = await SessionsOfAsync(p.Huda, p.Iep, p.Speech);

        // Placed first and dated then, it is only dated.
        foreach (HttpResponseMessage answer in await InTurnInTheBranchAsync(
            () => TryPlaceAsync(p.Huda, p.Service, Wednesday), () => TryPlanAsync(p.Layla, sessions[0], Thursday)))
        {
            await ReadAsync(Task.FromResult(answer));
        }

        Assert.Equal($"1@{Thursday}", LineOf(await ScheduleAsync(p.Huda)));

        // Dated first, it is no longer the next one.
        foreach (HttpResponseMessage answer in await InTurnInTheBranchAsync(
            () => TryPlanAsync(p.Layla, sessions[1], Thursday), () => TryPlaceAsync(p.Huda, p.Service, Wednesday)))
        {
            await ReadAsync(Task.FromResult(answer));
        }

        Assert.Equal($"1@{Thursday} 2@{Thursday} 3@{Wednesday}*", LineOf(await ScheduleAsync(p.Huda)));
    }

    [Fact]
    public async Task OfTwoApprovals_OneCounts_AndTheTeacherIsToldOnce()
    {
        using Planned p = await PlannedAsync();
        uint? version = VersionOf(await PlaceAsync(p.Huda, p.Service, Wednesday));

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(
            () => TryApproveWeekAsync(p.Huda, Wednesday, version), () => TryApproveWeekAsync(p.Layla, Wednesday, version));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.class_schedule.already_approved", Task.FromResult(answers[1]));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(p.Mohamed, ApprovedKey));
        Assert.Equal("huda", NameOf(HeaderOf(await ScheduleAsync(p.Layla)).GetProperty("approvedBy")));
    }

    [Fact]
    public async Task OfAnApprovalAndAPlaceBeforeIt_TheApprovalIsOfWhatWasNotSeen()
    {
        using Planned p = await PlannedAsync();
        uint? version = VersionOf(await PlaceAsync(p.Huda, p.Service, Wednesday));

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(
            () => TryPlaceAsync(p.Layla, p.Service, Thursday), () => TryApproveWeekAsync(p.Huda, Wednesday, version));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(answers[1]));
        Assert.Equal("Draft", StateOfWeek(await ScheduleAsync(p.Huda)));
    }

    [Fact]
    public async Task TheFirstPlaceOfAWeek_Twice_MakesOneClassSchedule()
    {
        using Planned p = await PlannedAsync();

        foreach (HttpResponseMessage answer in await InTurnInTheBranchAsync(
            () => TryPlaceAsync(p.Huda, p.Service, Wednesday), () => TryPlaceAsync(p.Layla, p.Service, Wednesday)))
        {
            await ReadAsync(Task.FromResult(answer));
        }

        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal($"1@{Wednesday}* 2@{Wednesday}*", LineOf(week));
        Assert.Equal("1 2", OrderOf(week, p.MohamedId, Wednesday));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.class_schedules"));
    }

    [Fact]
    public async Task OfTwoCopiesOfAWeek_TheSecondIsRefused_AndSoIsOneAfterAPlace()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(() => TryCopyAsync(p.Huda, NextSunday), () => TryCopyAsync(p.Layla, NextSunday));
        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotEmpty, Task.FromResult(answers[1]));
        Assert.Equal("2@2030-01-23*", LineOf(await ScheduleAsync(p.Huda, NextSunday)));

        const string last = "2030-01-28";
        answers = await InTurnInTheBranchAsync(() => TryPlaceAsync(p.Huda, p.Service, last), () => TryCopyAsync(p.Layla, last));
        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotEmpty, Task.FromResult(answers[1]));
        Assert.Equal($"3@{last}*", LineOf(await ScheduleAsync(p.Huda, last)));
        Assert.Equal(3, await Factory.ScalarAsync<long>("select count(*) from iep.class_schedules"));
    }

    /// <summary>To end an IEP takes no lock of the branch.</summary>
    [Fact]
    public async Task ACopyThatWaitsForTheEndOfAnIep_TakesNothingOfIt()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        HttpResponseMessage[] answers = await InTurnAsync(p.World, () => TryCancelIepAsync(p.Huda, p.Iep), () => TryCopyAsync(p.Layla, NextSunday));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NothingToCopy, Task.FromResult(answers[1]));
        Assert.Equal(string.Empty, LineOf(await ScheduleAsync(p.Layla, NextSunday)));
    }

    [Fact]
    public async Task ASessionThatIsStartedWhileItIsMoved_StaysWhereItWasStarted()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        JsonElement item = ItemWith(await ApproveWeekAsync(p.Huda), 1);
        JsonElement session = (await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech))[0];

        HttpResponseMessage[] answers = await InTurnAsync(
            p.World, () => TryStartAsync(p.Mohamed, session), () => TryChangeAsync(p.Huda, item, Thursday));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, Task.FromResult(answers[1]));
    }

    /// <summary>The outbox of two hosts can deliver two changes at the same moment.</summary>
    [Fact]
    public async Task TwoChangesThatAreDeliveredAtOnce_GiveOneMessage()
    {
        using Planned p = await PlannedAsync();
        Guid huda = await HudaIdAsync();
        ClassScheduleChanged Change() => new(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Riyadh, new DateOnly(2030, 1, 13), [p.MohamedId], huda);

        await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)",
            [("key", AdvisoryLocks.Key($"notifications.unread:{ChangedKey}:/iep/sessions?week={LastSunday}", p.MohamedId))],
            () => DeliverAsync(Change()), () => DeliverAsync(Change()));

        Assert.Single(await ToldAsync(p.Mohamed, ChangedKey));
    }

    private async Task<HttpResponseMessage> DeliverAsync(ClassScheduleChanged change)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        foreach (IIntegrationEventHandler<ClassScheduleChanged> handler in scope.ServiceProvider.GetServices<IIntegrationEventHandler<ClassScheduleChanged>>())
        {
            await handler.HandleAsync(change, CancellationToken.None);
        }

        return new HttpResponseMessage(HttpStatusCode.OK);
    }
}
