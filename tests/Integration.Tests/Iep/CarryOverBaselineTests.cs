using System.Text.Json;
using System.Text.Json.Nodes;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issues 85 and 98: an objective that goes on to the next IEP starts from its latest result there.</summary>
public sealed class CarryOverBaselineTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    [Fact]
    public async Task TheLatestResultThatCounts_IsTheNewBaseline_AndWithoutOneTheOldBaselineStays()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 4);
        await MeasureAsync(r, Says, baseline: 2);
        await HoldEachAsync(
            r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6), Score(Own(r.Iep, Looks), 7), Percent(Own(r.Iep, Answers), 5, 6), Percent(Own(r.Iep, Answers), 1, 3));
        JsonElement next = await PrepareNextAsync(r.Huda, r.Iep);

        JsonElement offer = await GetAsync(r.Huda, $"{IepUrl(Id(next))}/carry-over");
        JsonElement read = await ReadAsync(TryPostAsync(
            r.Huda, next, "carry-over", new { objectiveIds = new[] { Looks, Says, Answers, Shares }.Select(o => Id(Own(r.Iep, o))) }));

        Assert.Equal([(Answers, "InProgress", 83.33m, Today), (Looks, "InProgress", 7m, Today), (Says, "NotStarted", 2m, Today), (Shares, "NotStarted", null, null)],
            offer.GetProperty("objectives").EnumerateArray()
                .Select(o => (Text(o.GetProperty("performance"), "en"), Text(o, "status"), NumberOf(o, "baseline"), Text(o, "baselineOn")))
                .OrderBy(o => o.Item1, StringComparer.Ordinal));
        Assert.Equal([(Answers, 83.33m, false), (Looks, 7m, false), (Says, 2m, true), (Shares, null, false)],
            ObjectivesOf(read).Select(o => (Text(o.GetProperty("performance"), "en"), NumberOf(o, "baseline"), Is(o, "isBaselineCorrected")))
                .OrderBy(o => o.Item1, StringComparer.Ordinal));

        // It says more than a point of the old diagnosis, so it stays when the points change. One without a baseline reads it from them.
        read = await CoverAsync(Looks, "Entry EYE");
        Assert.Equal(7m, NumberOf(Own(read, Looks), "baseline"));
        read = await CoverAsync(Shares, "Entry NAME");
        Assert.Equal(0m, NumberOf(Own(read, Shares), "baseline"));

        Task<JsonElement> CoverAsync(string performance, string point) => ReadAsync(TryEditObjectiveAsync(
            r.Huda, read, Own(read, performance), v => v["pointIds"] = new JsonArray([.. PointIds(read, point).Select(p => (JsonNode)p)])));
    }
}
