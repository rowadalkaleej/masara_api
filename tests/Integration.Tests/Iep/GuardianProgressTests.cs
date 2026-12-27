using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issues 98 and 87: what the guardians read of the progress, once a Supervisor shows it. <see cref="GuardianIepTests"/> has the fields of
/// the answer.</summary>
public sealed class GuardianProgressTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string Part = "Progress";
    private const string NewsKey = "iep.news_to_read";

    [Fact]
    public async Task TheyReadIt_WhenASupervisorShowsIt_WithRuleMetAsInProgress_AndWithoutWhatIsForTheStaff()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await MeasureAsync(r, Looks, baseline: 0, rule: (1, true));
        await MeasureAsync(r, Answers, baseline: 0);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10), Percent(Own(r.Iep, Answers), 5, 5), Percent(Own(r.Iep, Answers), 1, 3));
        Assert.False((await MineAsync(guardian, r)).TryGetProperty("progress", out _));

        // The goals are off.
        await ShowAsync(r, Part);

        JsonElement mine = await MineAsync(guardian, r);
        JsonElement progress = mine.GetProperty("progress");
        Assert.Equal("50%, 0 of 4 mastered", AverageOf(progress));
        JsonElement goal = Assert.Single(progress.GetProperty("goals").EnumerateArray().ToArray());
        Assert.Equal("50%, 0 of 4 mastered", AverageOf(goal));
        Assert.Equal(
            [(Answers, "InProgress", 100m, 33.33m), (Looks, "InProgress", 100m, 10m), (Says, "NotStarted", null, null), (Shares, "NotStarted", null, null)],
            goal.GetProperty("objectives").EnumerateArray().Select(o => (
                Text(o.GetProperty("performance"), "en")!, Text(o, "status")!, NumberOf(o, "percent"),
                IsNull(o, "latest") ? null : NumberOf(o.GetProperty("latest"), "value"))).OrderBy(o => o.Item1, StringComparer.Ordinal));
        Assert.All(
            ["RuleMet", "basedOn", "belowMinimum", "sessionId", "masteryRule", Id(r.Sessions[0]).ToString(), Id(Own(r.Iep, Looks)).ToString()],
            hidden => Assert.DoesNotContain(hidden, mine.GetRawText(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ANewTargetOrBaseline_IsNews_AndSoIsShowingThePart_OnceSomethingHasBegun_ButNoSessionIs()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await DrainOutboxAsync();
        await ReadAllAsync();

        // The services were shown from the activation on, and the goals are off from here on.
        await ShowAsync(r, "Services", Part);
        await AssertNewsAsync(0, "nothing has begun");

        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await AssertNewsAsync(0, "a session is no news");
        await ShowAsync(r, "Services");
        await ShowAsync(r, "Services", Part);
        await AssertNewsAsync(1, "the progress has something to show");

        await MeasureAsync(r, Looks, target: 8);
        await AssertNewsAsync(2, "another target");
        await MeasureAsync(r, Looks, rule: (2, false));
        await AssertNewsAsync(2, "the mastery rule is for the staff");

        async Task AssertNewsAsync(int count, string because)
        {
            await DrainOutboxAsync();
            Assert.Equal((count, because), ((await ToldAsync(guardian, NewsKey)).Length, because));
            await ReadAllAsync();
        }

        Task ReadAllAsync() => SendAsync(guardian, HttpMethod.Post, "/api/v1/notifications/me/read-all", null, System.Net.HttpStatusCode.NoContent);
    }

    private static Task ShowAsync(Recording r, params string[] parts) => ReadAsync(TryPutAsync(r.Huda, r.Iep, "guardian-view", new { guardianSees = parts }));

    private static async Task<JsonElement> MineAsync(HttpClient guardian, Recording r) =>
        Assert.Single((await GetAsync(guardian, $"/api/v1/iep/my-children/{r.World.Student}/ieps")).GetProperty("ieps").EnumerateArray().ToArray());
}
