using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-007: a user assigned to several branches can switch between the branches they may work in.</summary>
public sealed class AC007_SwitchBranchesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Sara_SwitchesRiyadhToJeddah_AndHerPermissionsFollow()
    {
        using HttpClient sara = await Factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);

        JsonElement mine = await (await sara.GetAsync(TestApi.Url("/api/v1/identity/me/branches"))).ReadAsync<JsonElement>();
        Assert.Equal(["JED", "RUH"], mine.EnumerateArray().Select(b => b.GetProperty("code").GetString()).Order());

        sara.WorkIn(Riyadh);
        Assert.Contains("identity.users.create", await PermissionsAsync(sara));
        sara.WorkIn(Jeddah);
        Assert.DoesNotContain("identity.users.create", await PermissionsAsync(sara));
    }
}
