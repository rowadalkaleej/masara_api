using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-011 (one organization): the organization administrator sets the global values, including the
/// ones no branch may override.</summary>
public sealed class AC011_OrganizationSettingsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Ahmed_SetsAGlobalValue_AndAGlobalOnlyOne()
    {
        using HttpClient ahmed = await AhmedAsync();

        HttpResponseMessage set = await SetAsync(ahmed, "localization.defaultLanguage/global", "en");
        JsonElement row = await set.ReadAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal("global", row.GetProperty("source").GetString());
        Assert.Equal("default", row.GetProperty("inheritedFrom").GetString());

        Assert.Equal(HttpStatusCode.OK, (await SetAsync(ahmed, "security.session.accessTokenMinutes/global", 30)).StatusCode);
        HttpResponseMessage branch = await SetAsync(ahmed, $"security.session.accessTokenMinutes/branches/{Riyadh}", 20);
        Assert.Equal(HttpStatusCode.Conflict, branch.StatusCode);
        Assert.Equal("configuration.settings.not_overridable", await branch.CodeAsync());
    }
}
