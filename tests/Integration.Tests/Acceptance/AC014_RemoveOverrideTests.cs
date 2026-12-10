using System.Net;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-014: removing an override restores the applicable inherited value.</summary>
public sealed class AC014_RemoveOverrideTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task RemovingJeddahsOverride_RestoresTheGlobalArabic()
    {
        using HttpClient ahmed = await AhmedAsync();
        await SetAsync(ahmed, "localization.defaultLanguage/global", "ar");
        await SetAsync(ahmed, $"localization.defaultLanguage/branches/{Jeddah}", "en");

        HttpResponseMessage branch = await ahmed.DeleteAsync(TestApi.Url($"{Settings}/localization.defaultLanguage/branches/{Jeddah}"));
        JsonElement row = await branch.ReadAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, branch.StatusCode);
        Assert.Equal("global", row.GetProperty("source").GetString());
        Assert.Equal("ar", await EffectiveAsync(ahmed, Jeddah, "localization.defaultLanguage"));
    }
}
