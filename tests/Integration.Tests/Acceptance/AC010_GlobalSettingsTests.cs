using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-010: global settings are available as platform-wide defaults.</summary>
public sealed class AC010_GlobalSettingsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task AGlobalValue_AppliesToEveryCompanyAndBranchThatDoesNotOverrideIt()
    {
        using HttpClient admin = await AdminAsync();
        using HttpClient ahmed = await AhmedAsync();

        Assert.Equal(HttpStatusCode.OK, (await SetAsync(admin, "localization.timeZone/global", "Asia/Dubai")).StatusCode);

        JsonElement company = (await RowsAsync(ahmed, "company"))["localization.timeZone"];
        Assert.Equal("Asia/Dubai", company.GetProperty("value").GetString());
        Assert.Equal("global", company.GetProperty("source").GetString());
        foreach (Guid branch in new[] { Riyadh, Jeddah, Dammam })
        {
            Assert.Equal("Asia/Dubai", await EffectiveAsync(ahmed, branch, "localization.timeZone"));
        }
    }

    [Fact]
    public async Task OnlyThePlatformAdministrator_EditsGlobalValues()
    {
        using HttpClient ahmed = await AhmedAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(ahmed, "localization.timeZone/global", "Asia/Dubai")).StatusCode);
    }
}
