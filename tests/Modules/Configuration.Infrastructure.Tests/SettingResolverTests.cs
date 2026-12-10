using System.Text.Json;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Configuration.Infrastructure.Settings;
using Identity.Contracts;

namespace Configuration.Infrastructure.Tests;

/// <summary>BR-CFG-005 as a pure function, told with the BRD's language example.</summary>
public class SettingResolverTests
{
    private static readonly JsonElement English = JsonSerializer.SerializeToElement("en");
    private static readonly JsonElement Arabic = JsonSerializer.SerializeToElement("ar");
    private static readonly CatalogEntry Language = SettingCatalogTests.Catalog().Get(ConfigurationSettings.DefaultLanguage);

    [Fact]
    public void Riyadh_InheritsTheGlobalArabic()
    {
        Resolution r = SettingResolver.Resolve(Language, SettingLevel.Branch, new StoredValues(Arabic, null));

        Assert.Equal("ar", r.Value.GetString());
        Assert.Equal(SettingSource.Global, r.Source);
        Assert.Equal(SettingSource.Global, r.InheritedFrom);
    }

    [Fact]
    public void Jeddah_UsesItsOwnEnglish_AndWouldInheritArabic()
    {
        Resolution r = SettingResolver.Resolve(Language, SettingLevel.Branch, new StoredValues(Arabic, English));

        Assert.Equal("en", r.Value.GetString());
        Assert.Equal(SettingSource.Branch, r.Source);
        Assert.Equal("ar", r.Inherited.GetString());
        Assert.Equal(SettingSource.Global, r.InheritedFrom);
    }

    [Fact]
    public void NoStoredValue_UsesTheDefault()
    {
        Resolution r = SettingResolver.Resolve(Language, SettingLevel.Branch, default);

        Assert.Equal("ar", r.Value.GetString());
        Assert.Equal(SettingSource.Default, r.Source);
        Assert.Equal(SettingSource.Default, r.InheritedFrom);
    }

    [Fact]
    public void Global_InheritsOnlyTheDefault()
    {
        Resolution r = SettingResolver.Resolve(Language, SettingLevel.Global, new StoredValues(English, Arabic));

        Assert.Equal("en", r.Value.GetString());
        Assert.Equal(SettingSource.Global, r.Source);
        Assert.Equal(SettingSource.Default, r.InheritedFrom);
    }

    [Fact]
    public void AnOverrideAtALevelNoLongerAllowed_IsIgnoredAndFlagged()
    {
        CatalogEntry globalOnly = SettingCatalogTests.Catalog().Get(IdentitySettings.LockoutMaxFailedAttempts);
        JsonElement seven = JsonSerializer.SerializeToElement(7);

        Resolution r = SettingResolver.Resolve(globalOnly, SettingLevel.Branch, new StoredValues(null, seven));

        Assert.Equal(5, r.Value.GetInt32());
        Assert.Equal(SettingSource.Default, r.Source);
        Assert.True(r.IgnoredOverride);
    }
}
