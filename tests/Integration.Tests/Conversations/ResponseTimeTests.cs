using System.Net;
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

    private static int? WorkingDays(JsonElement responseTime) =>
        responseTime.GetProperty("workingDays") is { ValueKind: not JsonValueKind.Null } days ? days.GetInt32() : null;
}
