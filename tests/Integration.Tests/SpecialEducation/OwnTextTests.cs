using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Outbox;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.OwnText;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// A care team member's own text joins the catalog only by the Head Supervisor's decision. The tests hand an approved one over
/// themselves, the way the Iep module does: on the outbox. <see cref="Iep.IepOwnTextToCatalogTests"/> goes through both modules.
/// </summary>
public sealed class OwnTextTests(ApiFactory factory) : ObjectiveTestBase(factory)
{
    private const string OwnText = $"{Catalog}/own-text";

    private static readonly ObjectiveWording Written = new(
        new("يروي قصة قصيرة", "Tells a short story"), new("أمام زملائه", "In front of classmates"), new("في ٣ من ٤ محاولات", "In 3 of 4 tries"));

    [Fact]
    public async Task AnApprovedPendingObjective_Waits_WithItsWordingItsSkillItemAndItsIep()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "STORY");
        Assert.Empty(await ItemsAsync(layla, OwnText));

        PendingObjectiveApproved first = Approved(item);
        await HandOverAsync(first);
        await HandOverAsync(first with { EventId = Guid.CreateVersion7() });
        PendingObjectiveApproved second = Approved(item, Written with { Performance = new("يحكي", null) }) with { OccurredAtUtc = first.OccurredAtUtc.AddMinutes(1) };
        await HandOverAsync(second);

        JsonElement[] waiting = await ItemsAsync(layla, OwnText);
        Assert.Equal([first.PendingObjectiveId, second.PendingObjectiveId], waiting.Select(Id));
        Assert.Equal(first.IepId, waiting[0].GetProperty("iepId").GetGuid());
        Assert.Equal(Written, waiting[0].GetProperty("wording").Deserialize<ObjectiveWording>(JsonSerializerOptions.Web));
        JsonElement skillItem = waiting[0].GetProperty("skillItem");
        Assert.Equal(item, Id(skillItem));
        Assert.Equal("Rating", skillItem.GetProperty("type").GetString());
        Assert.Equal(place.SkillArea, Id(skillItem.GetProperty("skillArea")));
        Assert.Equal(place.Domain, Id(skillItem.GetProperty("domain")));

        // It waits: nothing joined the catalog by itself.
        Assert.Empty(await ItemsAsync(layla, Objectives));
    }

    [Fact]
    public async Task AddAsIs_CreatesAnObjectiveWithTheSameWording_LinkedToTheSkillItem()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "STORY");
        PendingObjectiveApproved approved = await WaitingAsync(item);

        Guid objective = (await DecideAsync(layla, approved, new { decision = "AddAsIs", goalId = place.Goal })).GetProperty("objectiveId").GetGuid();

        JsonElement added = Assert.Single((await GetAsync(layla, $"{SkillItems}/{item}/objectives")).EnumerateArray());
        Assert.Equal(objective, Id(added));
        Assert.Equal(place.Goal, Id(added.GetProperty("goal")));
        Assert.Equal(Written, WordingOf(added));
        Assert.Equal("Rating", added.GetProperty("measurementType").GetString());
        Assert.Equal(10, added.GetProperty("target").GetDecimal());
        Assert.True(added.GetProperty("isReviewed").GetBoolean());
        Assert.Empty(await ItemsAsync(layla, OwnText));
    }

    [Fact]
    public async Task EditAndAdd_CreatesAnObjectiveWithTheEditedWording_AndTheOwnTextKeepsItsOwn()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "STORY");
        PendingObjectiveApproved approved = await WaitingAsync(item);
        long queued = await QueuedAsync();
        ObjectiveWording edited = Written with { Performance = new("يروي قصة من ثلاثة أحداث", "Tells a story of three events") };

        await DecideAsync(layla, approved, new { decision = "EditAndAdd", goalId = place.Goal, wording = edited });

        Assert.Equal(edited, WordingOf(Assert.Single((await GetAsync(layla, $"{SkillItems}/{item}/objectives")).EnumerateArray())));
        Assert.Empty(await ItemsAsync(layla, OwnText));

        // The decision is all that changed in the own text, and nothing is sent back to the IEP.
        JsonElement change = (await ItemsAsync(layla, $"/api/v1/audit?module=catalog&entityId={approved.PendingObjectiveId}"))[0];
        Assert.Equal("layla@masara.test", change.GetProperty("userEmail").GetString());
        Assert.Equal(["DecidedAt", "DecidedBy", "Decision", "ObjectiveId"],
            change.GetProperty("changedColumns").EnumerateArray().Select(c => c.GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal(queued, await QueuedAsync());
    }

    [Fact]
    public async Task KeepOnThisIepOnly_AddsNothingToTheCatalog()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "STORY");
        PendingObjectiveApproved approved = await WaitingAsync(item);

        JsonElement decided = await DecideAsync(layla, approved, new { decision = "KeepOnIepOnly" });

        Assert.Equal(JsonValueKind.Null, decided.GetProperty("objectiveId").ValueKind);
        Assert.Empty(await ItemsAsync(layla, OwnText));
        Assert.Empty(await ItemsAsync(layla, Objectives));

        // Decided once: neither a second decision nor a second hand-over brings it back.
        await HandOverAsync(approved with { EventId = Guid.CreateVersion7() });
        Assert.Empty(await ItemsAsync(layla, OwnText));
        HttpResponseMessage again = await layla.PostAsJsonAsync(DecisionOf(approved), new { decision = "AddAsIs", goalId = place.Goal });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("catalog.own_text.already_decided", await again.CodeAsync());
        Assert.Empty(await ItemsAsync(layla, Objectives));
        await SendAsync(layla, HttpMethod.Post, $"{OwnText}/{Guid.CreateVersion7()}/decision", new { decision = "KeepOnIepOnly" }, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task OnlyTheHeadSupervisor_SeesTheWaitingList_AndDecides()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        PendingObjectiveApproved approved = await WaitingAsync(await RatedItemAsync(layla, place, "STORY"));

        foreach (HttpClient client in (HttpClient[])[.. await ReadersAsync(), await AdminAsync(), await GuardianAsync()])
        {
            await SendAsync(client, HttpMethod.Get, OwnText, null, HttpStatusCode.Forbidden);
            foreach (string decision in new[] { "AddAsIs", "EditAndAdd", "KeepOnIepOnly" })
            {
                HttpResponseMessage refused = await client.PostAsJsonAsync(DecisionOf(approved), new { decision, goalId = place.Goal });
                Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            }
        }

        Assert.Equal(approved.PendingObjectiveId, Id(Assert.Single(await ItemsAsync(layla, OwnText))));
        Assert.Empty(await ItemsAsync(layla, Objectives));
    }

    [Fact]
    public async Task ADecisionThatCannotBeCarriedOut_IsRefused_AndTheTextGoesOnWaiting()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        PendingObjectiveApproved approved = await WaitingAsync(await RatedItemAsync(layla, place, "STORY"), Written with { Condition = new("أمام زملائه", null) });
        string url = $"{OwnText}/{approved.PendingObjectiveId}/decision";
        Guid goalId = place.Goal;

        await AssertInvalidAsync(layla, url, new { }, "decision");
        await AssertInvalidAsync(layla, url, new { decision = "Later" }, "decision");
        await AssertInvalidAsync(layla, url, new { decision = "EditAndAdd", wording = Written }, "goalId");
        await AssertInvalidAsync(layla, url, new { decision = "EditAndAdd", goalId = place.Domain, wording = Written }, "goalId");
        await AssertInvalidAsync(layla, url, new { decision = "AddAsIs", goalId, wording = Written }, "wording");
        await AssertInvalidAsync(layla, url, new { decision = "KeepOnIepOnly", goalId }, "goalId");
        await AssertInvalidAsync(layla, url, new { decision = "EditAndAdd", goalId }, "wording.performance.ar");
        await AssertInvalidAsync(layla, url,
            new { decision = "EditAndAdd", goalId, wording = Written with { Performance = new(new string('ا', 201), "Tells") } }, "wording.performance.ar");

        // Written in Arabic only, it cannot join as it is: the catalog is in both languages.
        await AssertInvalidAsync(layla, url, new { decision = "AddAsIs", goalId }, "wording.condition.en");
        Assert.Single(await ItemsAsync(layla, OwnText));
        Assert.Empty(await ItemsAsync(layla, Objectives));
        await DecideAsync(layla, approved, new { decision = "EditAndAdd", goalId, wording = Written });
        Assert.Empty(await ItemsAsync(layla, OwnText));
    }

    [Fact]
    public async Task AnOwnTextForAQuantityItem_JoinsAsAQuantity_WithTheItemsOwnTarget()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await QuantityItemAsync(layla, place, "WPM", 60);
        await DecideAsync(layla, await WaitingAsync(item), new { decision = "AddAsIs", goalId = place.Goal });

        JsonElement added = Assert.Single((await GetAsync(layla, $"{SkillItems}/{item}/objectives")).EnumerateArray());
        Assert.Equal("Quantity", added.GetProperty("measurementType").GetString());
        Assert.Equal(60, added.GetProperty("target").GetDecimal());
        Assert.Matches("^OWN-[A-HJKMNP-Z2-9]{10}$", added.GetProperty("code").GetString());
    }

    [Fact]
    public async Task EachHeadSupervisor_IsToldOnce_InTheApp_ThatATextWaits_AndNobodyElseIs()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "noura", "special_education_supervisor");
        using HttpClient noura = await SignInNewUserAsync("noura");
        HttpClient[] others = [.. await ReadersAsync(), await AdminAsync(), await GuardianAsync()];
        Place place = await PlaceAsync(layla);
        PendingObjectiveApproved approved = await WaitingAsync(await RatedItemAsync(layla, place, "STORY"));

        // The same events again, and the same objective in another event.
        await DeliverAgainAsync();
        await HandOverAsync(approved with { EventId = Guid.CreateVersion7() });

        foreach (HttpClient head in new[] { layla, noura })
        {
            JsonElement told = Assert.Single(await ToldAsync(head));
            Assert.Equal("/catalog/own-text", told.GetProperty("link").GetString());
            Assert.Equal(JsonValueKind.Null, told.GetProperty("studentId").ValueKind);
            foreach (string written in new[] { approved.PerformanceAr!, approved.PerformanceEn!, approved.ConditionAr!, approved.ConditionEn!, approved.CriterionAr!, approved.CriterionEn!, "STORY" })
            {
                Assert.DoesNotContain(written, told.ToString(), StringComparison.Ordinal);
            }
        }

        foreach (HttpClient other in others)
        {
            Assert.Empty(await ToldAsync(other));
        }

        // The administrator's log of what was sent by SMS or email has none of it.
        Assert.DoesNotContain(await ItemsAsync(others[0], "/api/v1/notifications/deliveries"), d => d.GetProperty("templateKey").GetString() == "catalog.own_text_waiting");

        // Another text is another notification; the decision is none.
        PendingObjectiveApproved second = await WaitingAsync(await RatedItemAsync(layla, place, "SONG"));
        await DecideAsync(layla, second, new { decision = "KeepOnIepOnly" });
        await Factory.ProcessOutboxAsync();
        Assert.Equal(2, (await ToldAsync(noura)).Length);
    }

    private static async Task<JsonElement[]> ToldAsync(HttpClient client) =>
        [.. (await GetAsync(client, "/api/v1/notifications/me?pageSize=100")).GetProperty("page").GetProperty("items").EnumerateArray()
            .Where(n => n.GetProperty("templateKey").GetString() == "catalog.own_text_waiting")];

    private static PendingObjectiveApproved Approved(Guid skillItem, ObjectiveWording? wording = null)
    {
        (LocalizedText? performance, LocalizedText? condition, LocalizedText? criterion) = wording ?? Written;
        return new(Guid.CreateVersion7(), DateTimeOffset.UtcNow.AddHours(-1), Guid.CreateVersion7(), Guid.CreateVersion7(), skillItem,
            performance?.Ar, performance?.En, condition?.Ar, condition?.En, criterion?.Ar, criterion?.En);
    }

    private async Task<PendingObjectiveApproved> WaitingAsync(Guid skillItem, ObjectiveWording? wording = null)
    {
        PendingObjectiveApproved approved = Approved(skillItem, wording);
        await HandOverAsync(approved);
        return approved;
    }

    private async Task HandOverAsync(PendingObjectiveApproved approved)
    {
        using (IServiceScope scope = Factory.Services.CreateScope())
        {
            SharedDbContext db = scope.ServiceProvider.GetRequiredService<SharedDbContext>();
            db.Outbox().Enqueue(approved);
            await db.SaveChangesAsync();
        }

        await Factory.ProcessOutboxAsync();
    }

    /// <summary>Every event of the catalog once more, as when the host stopped before it could note the first time.</summary>
    private async Task DeliverAgainAsync()
    {
        int events = await Factory.ExecuteAsync("""
            update shared.outbox_messages set processed_utc = null, next_attempt_utc = occurred_utc
            where type like '%PendingObjectiveApproved%' or type like '%OwnTextWaiting%'
            """);
        Assert.Equal(2, events);
        await Factory.ProcessOutboxAsync();
    }

    private Task<long> QueuedAsync() => Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages");

    private static Uri DecisionOf(PendingObjectiveApproved approved) => TestApi.Url($"{OwnText}/{approved.PendingObjectiveId}/decision");

    private static Task<JsonElement> DecideAsync(HttpClient client, PendingObjectiveApproved approved, object decision) =>
        SendAsync(client, HttpMethod.Post, $"{OwnText}/{approved.PendingObjectiveId}/decision", decision, HttpStatusCode.OK);

    private static ObjectiveWording WordingOf(JsonElement objective) => new(
        objective.GetProperty("performance").Deserialize<LocalizedText>(JsonSerializerOptions.Web),
        objective.GetProperty("condition").Deserialize<LocalizedText>(JsonSerializerOptions.Web),
        objective.GetProperty("criterion").Deserialize<LocalizedText>(JsonSerializerOptions.Web));
}
