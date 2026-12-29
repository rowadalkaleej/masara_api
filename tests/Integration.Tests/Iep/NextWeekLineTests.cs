using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>The line "Next week's Class Schedule is not approved" of the branch overview. The next week goes from Sunday the 20th to Thursday the 24th.</summary>
public sealed class NextWeekLineTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    private const string Friday = "2030-01-18";

    [Fact]
    public async Task ItIsThereEveryDay_UntilTheNextWeekIsApproved_AndOnlyForWhoPlansIt()
    {
        using Planned p = await PlannedAsync();
        using HttpClient sara = await SaraAsync();
        Assert.Equal(NextSunday, await WeekAsync(p.Huda));
        Assert.Equal(NextSunday, await WeekAsync(p.World.Layla));
        Assert.Null(await WeekAsync(sara));
        Assert.Null(await WeekAsync(p.World.Layla, Jeddah));

        // A draft is not approved yet, and neither does this week count.
        await PlaceAsync(p.Huda, Id(p.Speech), Thursday);
        await ApproveWeekAsync(p.Huda);
        await PlaceAsync(p.Huda, Id(p.Speech), NextMonday);
        Assert.Equal(NextSunday, await WeekAsync(p.Huda));
        await ApproveWeekAsync(p.Huda, NextMonday);
        Assert.Null(await WeekAsync(p.Huda));

        // On the weekend it is still the next one. Once it has begun, it is the one after it.
        MoveToDate(Friday, 10);
        using HttpClient friday = await LaterAsync("huda");
        Assert.Null(await WeekAsync(friday));
        MoveToDate(NextSunday, 7);
        using HttpClient sunday = await LaterAsync("huda");
        Assert.Equal("2030-01-27", await WeekAsync(sunday));
    }

    [Fact]
    public async Task OnTheWeekend_ItIsAboutTheWeekThatComes()
    {
        using Planned p = await PlannedAsync();
        MoveToDate(Friday, 10);
        using HttpClient friday = await LaterAsync("huda");
        Assert.Equal(NextSunday, await WeekAsync(friday));
        MoveToDate("2030-01-19", 22);
        using HttpClient saturday = await LaterAsync("huda");
        Assert.Equal(NextSunday, await WeekAsync(saturday));
    }

    [Fact]
    public async Task ItIsNotThere_WithoutADayOfSchool()
    {
        using Planned p = await PlannedAsync();
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", NextSunday, NextThursday);
        Assert.Null(await WeekAsync(p.Huda));
    }

    /// <summary>One session a week, and that of the next week has its day.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ItIsNotThere_OnceTheOnlySessionOfTheWeekIsNotHeld(bool becauseTheIepEnds)
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w, sessionsPerWeek: 1);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, NextMonday));
        Assert.Equal(NextSunday, await WeekAsync(w.Huda));

        await ReadAsync(becauseTheIepEnds
            ? TryCancelIepAsync(w.Huda, await OnlyIepAsync(w.Huda, w.Student))
            : TryNotHeldAsync(w.Huda, (await SessionsOfAsync(w.Huda, iep, service))[0], "SchoolClosed"));

        Assert.Null(await WeekAsync(w.Huda));
    }

    /// <summary>The IEP stays Active until somebody ends it.</summary>
    [Fact]
    public async Task ItIsNotThere_ForAStudentWhoLeft()
    {
        using Planned p = await PlannedAsync();
        await WithdrawAsync(p.World.Ahmed, p.World.Student);
        await DrainOutboxAsync();

        Assert.Null(await WeekAsync(p.Huda));
    }

    private async Task<string?> WeekAsync(HttpClient client, Guid? branch = null) =>
        Text(await GetAsync(client, $"/api/v1/iep/overview?branchId={branch ?? Riyadh}"), "weekToApprove");
}
