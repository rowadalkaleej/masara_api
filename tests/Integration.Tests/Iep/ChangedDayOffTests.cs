using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>What a change of a Day off does to the sessions on its days, and who is told of it. Huda changes it, and Reem is another Supervisor of the branch. SPEECH has
/// a session on Wednesday and one on Thursday.</summary>
public sealed class ChangedDayOffTests(ApiFactory factory) : ReschedulingTestBase(factory)
{
    private const string Friday = "2030-01-18";

    [Fact]
    public async Task OtherDates_SendTheSessionsOfTheNewDays_AndThoseOfTheOldOnesNeedNoDecision()
    {
        using Planned p = await ApprovedAsync();
        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        Assert.Equal([$"1@{Wednesday} DayOff"], await WaitingAsync(p.Huda));

        await ChangeAsync(p.Huda, dayOff, Thursday);

        JsonElement item = Assert.Single(await ToRescheduleAsync(p.Huda));
        Assert.Equal([$"2@{Thursday} DayOff"], await WrittenAsync(item));
        Assert.Equal("العيد / Eid", DayOffIn(item.GetProperty("reasons")[0]));
    }

    [Fact]
    public async Task ASessionWaits_SinceItsOwnDayIsOff()
    {
        using Planned p = await ApprovedAsync();
        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Thursday);

        MoveToDate(Wednesday, 7);
        using HttpClient huda = await LaterAsync("huda");
        await ChangeAsync(huda, dayOff, Wednesday, Thursday);

        Assert.Equal([(Wednesday, Wednesday), (Thursday, Today)], (await ToRescheduleAsync(huda)).Select(s => (Text(s, "day"), Text(s, "waitingSince"))));
    }

    [Fact]
    public async Task TheOtherSupervisorsAreTold_OfTheNewDaysOnly_WithTheNumberOfSessionsOnThem()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(reem, DayOffKey));

        await ChangeAsync(p.Huda, dayOff, Wednesday, Friday);
        await DrainOutboxAsync();

        await AssertToldAsync(reem, (Wednesday, Wednesday, 1), (Thursday, Friday, 1));
        Assert.Contains((await ToldAsync(reem, DayOffKey)).Select(n => Text(n, "bodyAr")!), body => body.Contains("العيد", StringComparison.Ordinal));
        foreach (HttpClient other in new[] { p.Huda, p.World.Omar, p.Mohamed })
        {
            Assert.Empty(await ToldAsync(other, DayOffKey));
        }
    }

    [Theory]
    [InlineData(Wednesday, Thursday)] // other names only
    [InlineData(Thursday, Thursday)] // shorter
    [InlineData(Wednesday, Friday)] // a new day without a session
    public async Task NobodyIsTold_WhenNoSessionIsOnANewDay(string start, string end)
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday, Thursday);
        await DrainOutboxAsync();

        await ChangeAsync(p.Huda, dayOff, start, end);
        await DrainOutboxAsync();

        await AssertToldAsync(reem, (Wednesday, Thursday, 2));
    }

    /// <summary>Thursday is off already, so a message from Wednesday to Monday would give a number that is not that of its days.</summary>
    [Fact]
    public async Task NewDaysOnBothSides_AreTwoMessages_EachWithItsOwnNumber()
    {
        using Planned p = await ApprovedAsync();
        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 3), NextMonday));
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Thursday);
        await DrainOutboxAsync();

        await ChangeAsync(p.Huda, dayOff, Wednesday, NextMonday);
        await DrainOutboxAsync();

        await AssertToldAsync(reem, (Wednesday, Wednesday, 1), (Thursday, Thursday, 1), (Friday, NextMonday, 1));
    }

    [Fact]
    public async Task NobodyIsTold_OfAChangeThatIsTakenBack_OrOfADayOffThatIsRemovedByThen()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        await DrainOutboxAsync();

        await ChangeAsync(p.Huda, dayOff, Wednesday, Thursday);
        await ChangeAsync(p.Huda, dayOff, Wednesday);
        await DrainOutboxAsync();
        await ChangeAsync(p.Huda, dayOff, Thursday);
        await SendAsync(p.Huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{dayOff}", null, HttpStatusCode.NoContent);
        await DrainOutboxAsync();

        await AssertToldAsync(reem, (Wednesday, Wednesday, 1));
    }

    /// <summary>Several of them wait to be delivered when the first one is: each tells of the days that are off since then, as the Day off is now.</summary>
    [Fact]
    public async Task ADayThatIsOffAgainByThen_IsToldOnce()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday, Thursday);
        await ChangeAsync(p.Huda, dayOff, Wednesday);
        await ChangeAsync(p.Huda, dayOff, Wednesday, Friday);
        await DrainOutboxAsync();
        await AssertToldAsync(reem, (Wednesday, Wednesday, 1), (Thursday, Friday, 1));
    }

    [Fact]
    public async Task ADayOffInPlaceOfOneThatIsRemovedByThen_IsToldOnce_WithItsOwnName()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        Guid removed = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "الأول", Thursday);
        await SendAsync(p.Huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{removed}", null, HttpStatusCode.NoContent);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "الثاني", Thursday);
        await DrainOutboxAsync();

        Assert.Contains("الثاني", Text(Assert.Single(await ToldAsync(reem, DayOffKey)), "bodyAr"), StringComparison.Ordinal);
    }

    private async Task ChangeAsync(HttpClient client, Guid dayOff, string startDate, string? endDate = null)
    {
        using HttpResponseMessage changed = await client.PutAsJsonAsync(
            TestApi.Url($"{SchoolWorld.DaysOff(Riyadh)}/{dayOff}"), new { nameAr = "العيد", nameEn = "Eid", startDate, endDate });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
    }

    /// <summary>All messages about days off that the person has: the days that each names, and the number of sessions.</summary>
    private static async Task AssertToldAsync(HttpClient client, params (string From, string To, int Sessions)[] expected)
    {
        string[] told = [.. (await ToldAsync(client, DayOffKey)).Select(n => WithoutMarks(Text(n, "bodyEn")!))];
        Assert.Equal(expected.Length, told.Length);
        Assert.All(expected, e => Assert.Contains(told, body => body.Contains($"from {e.From} to {e.To}. Sessions that need a decision: {e.Sessions}.", StringComparison.Ordinal)));
    }

    private static string WithoutMarks(string text) => text.Replace("\u2068", "", StringComparison.Ordinal).Replace("\u2069", "", StringComparison.Ordinal);
}
