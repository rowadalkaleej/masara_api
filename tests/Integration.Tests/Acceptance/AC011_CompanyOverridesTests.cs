using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-011: company administrators can override permitted global settings.</summary>
public sealed class AC011_CompanyOverridesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Ahmed_OverridesAPermittedSetting_ButNotAPlatformOnlyOne()
    {
        using HttpClient admin = await AdminAsync();
        using HttpClient ahmed = await AhmedAsync();
        await SetAsync(admin, "localization.defaultLanguage/global", "en");

        HttpResponseMessage set = await SetAsync(ahmed, "localization.defaultLanguage/company", "ar");
        JsonElement row = await set.ReadAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal("company", row.GetProperty("source").GetString());
        Assert.Equal("en", row.GetProperty("inheritedValue").GetString());

        HttpResponseMessage platformOnly = await SetAsync(ahmed, "security.session.accessTokenMinutes/company", 30);
        Assert.Equal(HttpStatusCode.Conflict, platformOnly.StatusCode);
        Assert.Equal("configuration.settings.not_overridable", await platformOnly.CodeAsync());
    }
}
