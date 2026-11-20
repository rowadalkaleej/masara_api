using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>
/// AC-009: administrators can activate and deactivate branches. Deactivation keeps the branch's users, role
/// assignments and history; the branch drops out of non-administrators' branch lists; reactivation restores it.
/// </summary>
public sealed class AC009_ActivateDeactivateBranchesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Ahmed_DeactivatesJeddah_SaraLosesItButKeepsRiyadh_AndReactivationRestoresIt()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await Factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, Riyadh);
        long assignments = await Factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments");
        Assert.Equal(["JED", "RUH"], await MyBranchCodesAsync(sara));

        Assert.Equal(HttpStatusCode.OK, (await ahmed.PostAsync(TestApi.Url($"/api/v1/organization/branches/{Jeddah}/deactivate"), null)).StatusCode);
        await Factory.ProcessOutboxAsync();

        // Sara still works in Riyadh; Jeddah has left her switcher and is closed to her.
        Assert.Equal(["RUH"], await MyBranchCodesAsync(sara));
        sara.WorkIn(Jeddah);
        Assert.NotEqual(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url($"/api/v1/organization/branches/{Jeddah}"))).StatusCode);

        // Nothing is deleted: assignments stay, Ahmed still sees the branch, its users and its history.
        Assert.Equal(assignments, await Factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments"));
        JsonElement jeddah = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/organization/branches/{Jeddah}"))).ReadAsync<JsonElement>();
        Assert.False(jeddah.GetProperty("isActive").GetBoolean());
        JsonElement users = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/organization/branches/{Jeddah}/users"))).ReadAsync<JsonElement>();
        Assert.Contains(users.GetProperty("items").EnumerateArray(), u => u.GetProperty("email").GetString() == ApiFactory.Sara);
        JsonElement history = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/organization/branches/{Jeddah}/history"))).ReadAsync<JsonElement>();
        Assert.Contains(history.GetProperty("items").EnumerateArray(),
            e => e.GetProperty("changedColumns").EnumerateArray().Any(c => c.GetString() == "IsActive"));

        // Reactivation gives Jeddah back to Sara.
        Assert.Equal(HttpStatusCode.OK, (await ahmed.PostAsync(TestApi.Url($"/api/v1/organization/branches/{Jeddah}/activate"), null)).StatusCode);
        await Factory.ProcessOutboxAsync();
        sara.WorkIn(Riyadh);
        Assert.Equal(["JED", "RUH"], await MyBranchCodesAsync(sara));
    }

    private static async Task<string[]> MyBranchCodesAsync(HttpClient client) =>
        [.. (await (await client.GetAsync(TestApi.Url("/api/v1/identity/me/branches"))).ReadAsync<JsonElement>())
            .EnumerateArray().Select(b => b.GetProperty("code").GetString()!).Order()];
}
