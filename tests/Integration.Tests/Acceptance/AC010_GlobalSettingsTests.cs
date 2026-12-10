using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-010: global settings are the organization-wide values every branch inherits.</summary>
public sealed class AC010_GlobalSettingsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task AGlobalValue_AppliesToEveryBranchThatDoesNotOverrideIt()
    {
        using HttpClient ahmed = await AhmedAsync();

        Assert.Equal(HttpStatusCode.OK, (await SetAsync(ahmed, "localization.timeZone/global", "Asia/Dubai")).StatusCode);

        JsonElement global = (await RowsAsync(ahmed, "global"))["localization.timeZone"];
        Assert.Equal("Asia/Dubai", global.GetProperty("value").GetString());
        Assert.Equal("global", global.GetProperty("source").GetString());
        foreach (Guid branch in new[] { Riyadh, Jeddah, Dammam })
        {
            Assert.Equal("Asia/Dubai", await EffectiveAsync(ahmed, branch, "localization.timeZone"));
        }
    }

    [Fact]
    public async Task OnlyOrganizationWideAdministrators_EditGlobalValues()
    {
        using HttpClient admin = await AdminAsync();
        using HttpClient sara = await SaraAsync();

        Assert.Equal(HttpStatusCode.OK, (await SetAsync(admin, "localization.timeZone/global", "Asia/Dubai")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(sara, "localization.timeZone/global", "Asia/Dubai")).StatusCode);
    }
}
