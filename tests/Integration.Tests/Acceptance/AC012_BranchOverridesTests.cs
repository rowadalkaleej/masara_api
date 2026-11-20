using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-012: branch administrators can override permitted company settings.</summary>
public sealed class AC012_BranchOverridesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Sara_OverridesRiyadh_ButNotACompanyOnlySetting()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        await SetAsync(ahmed, "localization.weekStartDay/company", "sunday");

        HttpResponseMessage set = await SetAsync(sara, $"localization.weekStartDay/branches/{Riyadh}", "saturday");
        JsonElement row = await set.ReadAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal("branch", row.GetProperty("source").GetString());
        Assert.Equal("saturday", await EffectiveAsync(sara, Riyadh, "localization.weekStartDay"));

        HttpResponseMessage companyOnly = await SetAsync(sara, $"security.lockout.maxFailedAttempts/branches/{Riyadh}", 4);
        Assert.Equal(HttpStatusCode.Conflict, companyOnly.StatusCode);
    }

    [Fact]
    public async Task Sara_WorkingInJeddah_StillOverridesRiyadh_ButNotJeddah()
    {
        using HttpClient sara = await Factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, Jeddah);

        Assert.Equal(HttpStatusCode.OK, (await SetAsync(sara, $"localization.weekStartDay/branches/{Riyadh}", "monday")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(sara, $"localization.weekStartDay/branches/{Jeddah}", "monday")).StatusCode);
    }
}
