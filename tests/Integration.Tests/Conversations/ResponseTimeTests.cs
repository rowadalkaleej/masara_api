using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>The response time: one number of working days for the whole school, set by its Supervisors.</summary>
public sealed class ResponseTimeTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task ItIsTwoWorkingDaysAtFirst_AndAnySupervisorOrTheHeadSupervisorSetsIt_ForTheWholeSchool()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient[] supervisors = [await w.HudaAsync(), await w.ReemAsync(), await w.LaylaAsync()];
        await EveryoneReadsAsync(2);

        for (int i = 0; i < supervisors.Length; i++)
        {
            Assert.Equal(i + 3, WorkingDays(await SetResponseTimeAsync(supervisors[i], i + 3)));
            await EveryoneReadsAsync(i + 3);
        }

        // Empty is a choice too, and lasts.
        Assert.Null(WorkingDays(await SetResponseTimeAsync(supervisors[0], null)));
        await EveryoneReadsAsync(null);

        async Task EveryoneReadsAsync(int? expected)
        {
            foreach (HttpClient supervisor in supervisors)
            {
                Assert.Equal(expected, WorkingDays(await ReadResponseTimeAsync(supervisor)));
            }
        }
    }

    [Fact]
    public async Task EveryoneElse_NeitherSetsNorReadsIt()
    {
        using ConversationWorld w = await WorldAsync();

        foreach (HttpClient other in new[]
        {
            await w.KhaledAsync(), await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.NoraAsync(), await w.AhmedAsync(),
            await w.PlatformAdministratorAsync(),
        })
        {
            Assert.Equal("conversations.response_time.not_allowed", Text(await SetResponseTimeAsync(other, 5, HttpStatusCode.Forbidden), "code"));
            Assert.Equal("conversations.response_time.not_allowed", Text(await ReadResponseTimeAsync(other, HttpStatusCode.Forbidden), "code"));
        }

        Assert.Equal(2, WorkingDays(await ReadResponseTimeAsync(await w.HudaAsync())));
    }

    [Fact]
    public async Task ItIsAWholeNumberAboveZero()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();

        foreach (int refused in new[] { 0, -1 })
        {
            JsonElement problem = await SetResponseTimeAsync(huda, refused, HttpStatusCode.BadRequest);
            Assert.Equal("workingDays", Text(Assert.Single(problem.GetProperty("errors").EnumerateArray()), "field"));
        }

        foreach (object refused in new object[] { 1.5, "two", true })
        {
            await SetResponseTimeAsync(huda, refused, HttpStatusCode.BadRequest);
        }

        // Left out is not the same as empty: it is refused.
        await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{Conversations}/response-time", new { }, HttpStatusCode.BadRequest);
        Assert.Equal(2, WorkingDays(await ReadResponseTimeAsync(huda)));
    }

    [Fact]
    public async Task TwoSupervisorsChangingIt_DoNotOverwriteEachOther()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        HttpClient reem = await w.ReemAsync();

        // Nothing was saved yet: what is suggested has version 0, and the first save is held to it like any other.
        await ItIsAsync(2, 0);
        uint first = Version(await SaveAsync(huda, 3, 0, HttpStatusCode.OK));
        Assert.NotEqual(0u, first);
        await RefusedAsync(reem, 5, 0);
        await ItIsAsync(3, first);

        uint second = Version(await SaveAsync(reem, 5, first, HttpStatusCode.OK));
        Assert.NotEqual(first, second);
        await RefusedAsync(huda, null, first);
        await ItIsAsync(5, second);

        async Task ItIsAsync(int workingDays, uint version)
        {
            using HttpResponseMessage read = await huda.GetAsync(TestApi.Url($"{Conversations}/response-time"));
            JsonElement body = await read.ReadAsync<JsonElement>();
            Assert.Equal((workingDays, version), (WorkingDays(body), Version(body)));
            Assert.Equal($"\"{version}\"", read.Headers.ETag?.Tag);
        }

        static async Task RefusedAsync(HttpClient client, int? workingDays, uint stale) =>
            Assert.Equal("common.concurrency_conflict", Text(await SaveAsync(client, workingDays, stale, HttpStatusCode.Conflict), "code"));
    }

    [Fact]
    public async Task EveryChange_IsInTheHistory_WithWhatItWasBefore()
    {
        using ConversationWorld w = await WorldAsync();
        await SetResponseTimeAsync(await w.HudaAsync(), 3);
        await SetResponseTimeAsync(await w.ReemAsync(), 5);

        // The newest first.
        JsonElement[] rows = Items(await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Get,
            "/api/v1/audit?module=conversations&entity=ResponseTimeSetting", null, HttpStatusCode.OK));
        Assert.Equal([("Update", "reem@masara.test"), ("Create", "huda@masara.test")], rows.Select(r => (Text(r, "action")!, Text(r, "userEmail")!)));
        Assert.Equal((3, 5), (Days(rows[0], "oldValues"), Days(rows[0], "newValues")));
        Assert.Equal(3, Days(rows[1], "newValues"));

        static int Days(JsonElement row, string values) => row.GetProperty(values).GetProperty("WorkingDays").GetInt32();
    }

    /// <summary>Saves it as someone who read this version of it.</summary>
    private static async Task<JsonElement> SaveAsync(HttpClient client, int? workingDays, uint version, HttpStatusCode expected)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{Conversations}/response-time")) { Content = JsonContent.Create(new { workingDays }) };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        using HttpResponseMessage response = await client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        return await response.ReadAsync<JsonElement>();
    }

    private static uint Version(JsonElement responseTime) => responseTime.GetProperty("version").GetUInt32();

    private static int? WorkingDays(JsonElement responseTime) =>
        responseTime.GetProperty("workingDays") is { ValueKind: not JsonValueKind.Null } days ? days.GetInt32() : null;
}
