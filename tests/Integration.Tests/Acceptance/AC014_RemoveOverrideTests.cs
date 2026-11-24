using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-014: removing an override restores the applicable inherited value.</summary>
public sealed class AC014_RemoveOverrideTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task RemovingJeddahsOverride_RestoresTheCompanyArabic_AndRemovingTheCompanysRestoresGlobal()
    {
        using HttpClient admin = await AdminAsync();
        using HttpClient ahmed = await AhmedAsync();
        await SetAsync(admin, "localization.defaultLanguage/global", "en");
        await SetAsync(ahmed, "localization.defaultLanguage/company", "ar");
        await SetAsync(ahmed, $"localization.defaultLanguage/branches/{Jeddah}", "en");

        HttpResponseMessage branch = await ahmed.DeleteAsync(TestApi.Url($"{Settings}/localization.defaultLanguage/branches/{Jeddah}"));
        Assert.Equal(HttpStatusCode.OK, branch.StatusCode);
        Assert.Equal("ar", await EffectiveAsync(ahmed, Jeddah, "localization.defaultLanguage"));

        JsonElement company = await (await ahmed.DeleteAsync(TestApi.Url($"{Settings}/localization.defaultLanguage/company"))).ReadAsync<JsonElement>();
        Assert.Equal("global", company.GetProperty("source").GetString());
        Assert.Equal("en", await EffectiveAsync(ahmed, Jeddah, "localization.defaultLanguage"));
    }
}
