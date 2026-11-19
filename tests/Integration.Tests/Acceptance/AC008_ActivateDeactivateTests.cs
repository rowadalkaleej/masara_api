using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-008: administrators can activate and deactivate user accounts.</summary>
public sealed class AC008_ActivateDeactivateTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Ahmed_DeactivatesAndReactivatesMohamed_AndBothAreInTheActivity()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}/deactivate"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);

        JsonElement inactive = await (await ahmed.GetAsync(TestApi.Url("/api/v1/identity/users?status=inactive"))).ReadAsync<JsonElement>();
        Assert.Equal(mohamedId, Assert.Single(inactive.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}/activate"), null)).StatusCode);
        using HttpClient back = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);

        JsonElement activity = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/identity/security-events?userId={mohamedId}&pageSize=50"))).ReadAsync<JsonElement>();
        string[] types = [.. activity.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("type").GetString()!)];
        Assert.Contains("userDeactivated", types);
        Assert.Contains("userActivated", types);
    }
}
