using System.Net;

namespace Integration.Tests.Acceptance;

/// <summary>AC-015: unauthorized configuration modifications are prevented, and nothing is stored.</summary>
public sealed class AC015_UnauthorizedChangesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task EveryUnauthorizedChange_IsRefused()
    {
        using HttpClient sara = await SaraAsync();
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient anonymous = Factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await SetAsync(anonymous, "localization.timeZone/company", "Asia/Dubai")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(mohamed, $"localization.timeZone/branches/{Riyadh}", "Asia/Dubai")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(sara, "localization.timeZone/company", "Asia/Dubai")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(sara, $"localization.timeZone/branches/{Jeddah}", "Asia/Dubai")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(sara, $"localization.timeZone/branches/{Dammam}", "Asia/Dubai")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(ahmed, "localization.timeZone/global", "Asia/Dubai")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(ahmed, $"{TestSettings.Restricted}/branches/{Riyadh}", true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(ahmed, "localization.timeZone/company", "Not/AZone")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(ahmed, "security.session.absoluteTimeoutHours/company", 0)).StatusCode);

        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from configuration.setting_values"));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from configuration.setting_changes"));
    }
}
