using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-013: the platform resolves effective settings according to the hierarchy (BRD §6.4 example).</summary>
public sealed class AC013_EffectiveSettingsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task GlobalArabic_RiyadhInheritsArabic_JeddahOverridesEnglish()
    {
        using HttpClient ahmed = await AhmedAsync();
        await SetAsync(ahmed, "localization.defaultLanguage/global", "ar");
        await SetAsync(ahmed, $"localization.defaultLanguage/branches/{Jeddah}", "en");

        JsonElement riyadh = (await RowsAsync(ahmed, $"branches/{Riyadh}"))["localization.defaultLanguage"];
        JsonElement jeddah = (await RowsAsync(ahmed, $"branches/{Jeddah}"))["localization.defaultLanguage"];

        Assert.Equal(("ar", "global"), (riyadh.GetProperty("value").GetString(), riyadh.GetProperty("source").GetString()));
        Assert.Equal(("en", "branch"), (jeddah.GetProperty("value").GetString(), jeddah.GetProperty("source").GetString()));
        Assert.Equal("ar", await EffectiveAsync(ahmed, Riyadh, "localization.defaultLanguage"));
        Assert.Equal("en", await EffectiveAsync(ahmed, Jeddah, "localization.defaultLanguage"));
        Assert.Equal("ar", await EffectiveAsync(ahmed, null, "localization.defaultLanguage"));
    }
}
