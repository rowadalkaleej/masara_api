using System.Text.Json;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Configuration.Infrastructure.Settings;
using Identity.Contracts;

namespace Configuration.Infrastructure.Tests;

public class SettingCatalogTests
{
    [Theory]
    [InlineData(IdentitySettings.PasswordMinLength, 8)]
    [InlineData(IdentitySettings.LockoutMaxFailedAttempts, 5)]
    [InlineData(IdentitySettings.LockoutDurationMinutes, 15)]
    [InlineData(IdentitySettings.AccessTokenMinutes, 15)]
    [InlineData(IdentitySettings.IdleTimeoutMinutes, 60)]
    [InlineData(IdentitySettings.AbsoluteTimeoutHours, 12)]
    [InlineData(IdentitySettings.ActivityRetentionDays, 365)]
    public void IdentitySecuritySettings_KeepTheirDefaults(string key, int expected) =>
        Assert.Equal(expected, Catalog().Get(key).Spec.DefaultValue.GetInt32());

    [Fact]
    public void UndeclaredKey_Throws() =>
        Assert.Throws<KeyNotFoundException>(() => Catalog().Get("security.unknown"));

    [Fact]
    public void KeyDeclaredTwice_FailsStartUp() =>
        Assert.Throws<InvalidOperationException>(() => new SettingCatalog([new IdentitySettings(), new IdentitySettings()]));

    [Fact]
    public void DefaultBreakingItsOwnRules_FailsStartUp() =>
        Assert.Throws<InvalidOperationException>(() => new SettingCatalog([new Provider(
            SettingDefinitionSpec.Integer("test.tooSmall", SettingCategory.General, @default: 1, min: 5))]));

    [Fact]
    public void MalformedKey_FailsStartUp() =>
        Assert.Throws<InvalidOperationException>(() => new SettingCatalog([new Provider(
            SettingDefinitionSpec.Boolean("Test.Upper", SettingCategory.General, @default: true))]));

    [Fact]
    public void Entries_AreOrderedByCategoryThenDeclaration()
    {
        SettingCatalog catalog = Catalog();

        Assert.Equal(
            [SettingCategory.General, SettingCategory.Localization, SettingCategory.Security],
            catalog.Entries.Select(e => e.Spec.Category).Distinct());
        Assert.Equal(ConfigurationSettings.DefaultLanguage,
            catalog.Entries.First(e => e.Spec.Category == SettingCategory.Localization).Spec.Key);
        Assert.Equal("Identity", catalog.Get(IdentitySettings.PasswordMinLength).Module);
        Assert.Equal("Configuration", catalog.Get(ConfigurationSettings.TimeZone).Module);
    }

    [Fact]
    public void SupportEmail_HasNoDefaultAndIsOptional()
    {
        CatalogEntry entry = Catalog().Get(ConfigurationSettings.SupportEmail);

        Assert.Equal(JsonValueKind.Null, entry.Spec.DefaultValue.ValueKind);
        Assert.False(entry.IsRequired);
    }

    internal static SettingCatalog Catalog() => new([new ConfigurationSettings(), new IdentitySettings()]);

    private sealed class Provider(params SettingDefinitionSpec[] specs) : ISettingDefinitionProvider
    {
        public IEnumerable<SettingDefinitionSpec> GetDefinitions() => specs;
    }
}
