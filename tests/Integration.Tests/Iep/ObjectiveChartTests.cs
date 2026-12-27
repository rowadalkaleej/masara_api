using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 98: what the chart of an objective is drawn from, and who reads it.</summary>
public sealed class ObjectiveChartTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string ObjectiveNotFound = "iep.objectives.not_found";

    [Fact]
    public async Task TheChart_HasEachResultByHeldDate_WithThoseBelowTheMinimum_TheBaselineAndTheTarget()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Answers, baseline: 20);
        MoveToDate(Thursday, 10);
        using HttpClient mohamed = await MohamedAsync();
        await HoldOnAsync(0, Thursday, Percent(Own(r.Iep, Answers), 2, 3));
        await HoldOnAsync(1, Today, Percent(Own(r.Iep, Answers), 3, 10));
        await HoldOnAsync(2, Wednesday, Percent(Own(r.Iep, Answers), 5, 5, "Verbal"));

        // Something else was worked on, and one is not signed.
        await HoldOnAsync(3, Wednesday, Score(Own(r.Iep, Looks), 5));

        JsonElement chart = await ChartAsync(mohamed, r, Answers);

        Assert.Equal(
            [(Id(r.Sessions[1]), Today, 30m, false), (Id(r.Sessions[2]), Wednesday, 100m, false), (Id(r.Sessions[0]), Thursday, 66.67m, true)],
            PointsIn(chart).Select(p => (p.GetProperty("sessionId").GetGuid(), Text(p, "heldDate"), NumberOf(p, "value")!.Value, Is(p, "belowMinimum"))));
        Assert.Equal((20m, 80m, "PercentCorrect", "HigherIsBetter"),
            (NumberOf(chart, "baseline"), NumberOf(chart, "target"), Text(chart, "measurementType"), Text(chart, "direction")));
        Assert.True(IsNull(chart, "unit"));
        Assert.Equal(
            "baseline changes direction followUpChecks measurementType objectiveId points target unit",
            string.Join(' ', chart.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));

        async Task HoldOnAsync(int session, string heldOn, object result)
        {
            await ReadAsync(TryStartAsync(mohamed, r.Sessions[session]));
            await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[session], RecordOf(heldOn, 45, null, null, result)));
        }
    }

    [Fact]
    public async Task AnotherTarget_Rule_OrBaseline_IsMarkedOnItsDay_AndNothingElseIs()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 4);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        JsonElement iep = await OnlyIepAsync(huda, r.World.Student);
        iep = await ReadAsync(TryEditObjectiveAsync(huda, iep, Own(iep, Looks), v => (v["target"], v["masteryRule"]!["sessions"], v["priority"]) = (8, 5, 1)));
        await ReadAsync(TryEditObjectiveAsync(huda, iep, Own(iep, Looks), v => v["priority"] = 2));
        await AssertInvalidAsync(TryCorrectBaselineAsync(huda, iep, Own(iep, Looks), 3, Today, " "), "reason");
        await ReadAsync(TryCorrectBaselineAsync(huda, iep, Own(iep, Looks), 3, Today, "SECRET-REASON"));

        JsonElement chart = await ChartAsync(huda, r, Looks);

        Assert.Equal(
            [(Today, "Baseline", 4m, null), (Wednesday, "Target", 8m, null), (Wednesday, "MasteryRule", null, "5 True"), (Wednesday, "Baseline", 3m, null)],
            MarksIn(chart));
        Assert.Equal((3m, 8m), (NumberOf(chart, "baseline"), NumberOf(chart, "target")));

        // The reason is in the history, with who and when.
        Assert.DoesNotContain("SECRET", chart.GetRawText(), StringComparison.Ordinal);
        JsonElement line = (await HistoryAsync(huda, iep))[0];
        Assert.Equal(("BaselineCorrected", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("baseline", "4", "3"), ("reason", null, "SECRET-REASON")], ChangesOf(line));
    }

    /// <summary>On a Draft nothing is counted yet, and what was marked in another measure would mean something else.</summary>
    [Fact]
    public async Task WhatChangedOnTheDraft_AndWhatWasMeasuredOtherwise_IsNotMarked()
    {
        using Recording r = await RecordingAsync();
        Assert.Empty(MarksIn(await ChartAsync(r.Huda, r, Says)));
        await MeasureAsync(r, Says, target: 7);
        Assert.Single(MarksIn(await ChartAsync(r.Huda, r, Says)));

        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        iep = await ReadAsync(TryEditObjectiveAsync(r.Huda, iep, Own(iep, Says), v =>
            (v["measurementType"], v["unit"], v["direction"], v["target"]) = ("Rating", null, null, 9)));
        Assert.Empty(MarksIn(await ChartAsync(r.Huda, r, Says)));
        await ReadAsync(TryEditObjectiveAsync(r.Huda, iep, Own(iep, Says), v => v["target"] = 10));

        Assert.Equal([(Today, "Target", 10m, null)], MarksIn(await ChartAsync(r.Huda, r, Says)));
    }

    [Fact]
    public async Task EveryReaderOfTheIep_ReadsIt_AndForTheOthersThereIsNone()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(r.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient outsider = await StaffAsync(r.World.Ahmed, "outsider", Specialist, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await MeasureAsync(r, Looks, baseline: 4);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 7));

        foreach (HttpClient reader in new[] { r.World.Layla, r.Huda, r.Mohamed, r.Rami, sara, coordinator, r.World.Ahmed })
        {
            Assert.Single(PointsIn(await ChartAsync(reader, r, Looks)));
            Assert.Equal("InProgress 50% of 1, 7", await StandingAsync(reader, r, Looks));
        }

        foreach (HttpClient stranger in new[] { r.World.Omar, outsider, guardian })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, stranger.GetAsync(TestApi.Url(ChartUrl(r, Id(Own(r.Iep, Looks))))));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, ObjectiveNotFound, r.Huda.GetAsync(TestApi.Url(ChartUrl(r, Guid.CreateVersion7()))));
    }

    private static string ChartUrl(Recording r, Guid objective) => $"{IepUrl(Id(r.Iep))}/objectives/{objective}/chart";

    private static Task<JsonElement> ChartAsync(HttpClient client, Recording r, string performance) => GetAsync(client, ChartUrl(r, Id(Own(r.Iep, performance))));

    private static JsonElement[] PointsIn(JsonElement chart) => [.. chart.GetProperty("points").EnumerateArray()];

    private static (string? Date, string? What, decimal? Value, string? Rule)[] MarksIn(JsonElement chart) =>
    [
        .. chart.GetProperty("changes").EnumerateArray().Select(c => (
            Text(c, "date"), Text(c, "what"), NumberOf(c, "value"),
            IsNull(c, "masteryRule") ? null : $"{Number(c.GetProperty("masteryRule"), "sessions")} {Is(c.GetProperty("masteryRule"), "consecutive")}")),
    ];
}
