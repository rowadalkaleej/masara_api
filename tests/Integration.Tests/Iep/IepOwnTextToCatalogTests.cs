using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 79: an approved objective in own words, from the IEP to the Head Supervisor's decision in the catalog. Each
/// decision leaves the IEP as it is.</summary>
public sealed class IepOwnTextToCatalogTests(ApiFactory factory) : IepTestBase(factory)
{
    private const string OwnText = $"{Catalog}/own-text";

    [Theory]
    [InlineData("AddAsIs")]
    [InlineData("EditAndAdd")]
    [InlineData("KeepOnIepOnly")]
    public async Task WhateverTheHeadSupervisorDecides_TheObjectiveOnTheIepStaysAsItIs(string decision)
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid goal = await GoalAsync(w);
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE", "Entry NAME"]));
        await DrainOutboxAsync();
        Assert.Empty(await ItemsAsync(w.Layla, OwnText));

        iep = await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep)));
        await DrainOutboxAsync();

        // The most important of its points is NAME.
        JsonElement waiting = Assert.Single(await ItemsAsync(w.Layla, OwnText));
        Assert.Equal((Id(Own(iep)), Id(iep)), (Id(waiting), waiting.GetProperty("iepId").GetGuid()));
        Assert.Equal(w.Entries.Name, Id(waiting.GetProperty("skillItem")));
        JsonElement wording = waiting.GetProperty("wording");
        Assert.Equal(("يروي قصة", "Tells a story"), Both(wording.GetProperty("performance")));
        Assert.Equal(("أمام زملائه", "In front of classmates"), Both(wording.GetProperty("condition")));
        Assert.Equal(("في ٣ من ٤ محاولات", "In 3 of 4 tries"), Both(wording.GetProperty("criterion")));
        Assert.Single(await ToldAsync(w.Layla, "catalog.own_text_waiting"));

        string before = (await OnlyIepAsync(w.Huda, w.Student)).GetRawText();
        int history = (await HistoryAsync(w.Huda, iep)).Length;
        JsonElement decided = await SendAsync(w.Layla, HttpMethod.Post, $"{OwnText}/{Id(waiting)}/decision", decision switch
        {
            "AddAsIs" => new { decision, goalId = goal },
            "EditAndAdd" => new { decision, goalId = goal, wording = Words(new { ar = "يروي قصة قصيرة", en = "Tells a short story" }) },
            _ => (object)new { decision },
        }, HttpStatusCode.OK);
        await DrainOutboxAsync();

        Assert.Equal(before, (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
        Assert.Equal(history, (await HistoryAsync(w.Huda, iep)).Length);
        Assert.Empty(await ItemsAsync(w.Layla, OwnText));
        Assert.Equal(decision == "KeepOnIepOnly", IsNull(decided, "objectiveId"));
        string[] added = [.. (await ItemsAsync(w.Layla, $"{Catalog}/objectives")).Select(o => Text(o, "nameEn")!)];
        Assert.Equal(decision switch { "AddAsIs" => ["Tells a story"], "EditAndAdd" => ["Tells a short story"], _ => Array.Empty<string>() }, added);
    }

    [Fact]
    public async Task AnApprovalThatIsDeliveredOrAskedTwice_WaitsInTheCatalogOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        JsonElement own = Own(iep);

        await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, own));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.not_waiting", TryApproveObjectiveAsync(w.Huda, iep, own));
        await DrainOutboxAsync();
        Assert.Equal(1, await Factory.ExecuteAsync(
            "update shared.outbox_messages set processed_utc = null, next_attempt_utc = occurred_utc where type like '%PendingObjectiveApproved%'"));
        await DrainOutboxAsync();
        Assert.Single(await ItemsAsync(w.Layla, OwnText));

        // Once it is decided, it does not come back.
        await SendAsync(w.Layla, HttpMethod.Post, $"{OwnText}/{Id(own)}/decision", new { decision = "KeepOnIepOnly" }, HttpStatusCode.OK);
        await Factory.ExecuteAsync(
            "update shared.outbox_messages set processed_utc = null, next_attempt_utc = occurred_utc where type like '%PendingObjectiveApproved%'");
        await DrainOutboxAsync();
        Assert.Empty(await ItemsAsync(w.Layla, OwnText));
        Assert.Single(await ToldAsync(w.Layla, "catalog.own_text_waiting"));
    }

    [Fact]
    public async Task ARejectedObjective_NeverReachesTheCatalog()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));

        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep)));
        await DrainOutboxAsync();

        Assert.Empty(await ItemsAsync(w.Layla, OwnText));
    }
}
