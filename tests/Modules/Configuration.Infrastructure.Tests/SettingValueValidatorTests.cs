using System.Text.Json;
using Configuration.Contracts;
using Configuration.Infrastructure.Settings;
using Identity.Contracts;

namespace Configuration.Infrastructure.Tests;

/// <summary>BR-CFG-007: type, then constraints, with the boundary values.</summary>
public class SettingValueValidatorTests
{
    private static readonly SettingCatalog Catalog = SettingCatalogTests.Catalog();

    [Theory]
    [InlineData(IdentitySettings.PasswordMinLength, "8", null)]
    [InlineData(IdentitySettings.PasswordMinLength, "128", null)]
    [InlineData(IdentitySettings.PasswordMinLength, "7", "configuration.value.out_of_range")]
    [InlineData(IdentitySettings.PasswordMinLength, "129", "configuration.value.out_of_range")]
    [InlineData(IdentitySettings.PasswordMinLength, "8.5", "configuration.value.invalid_type")]
    [InlineData(IdentitySettings.PasswordMinLength, "\"8\"", "configuration.value.invalid_type")]
    [InlineData(IdentitySettings.PasswordMinLength, "null", "configuration.value.required")]
    [InlineData(ConfigurationSettings.DefaultLanguage, "\"en\"", null)]
    [InlineData(ConfigurationSettings.DefaultLanguage, "\"fr\"", "configuration.value.not_allowed")]
    [InlineData(ConfigurationSettings.DefaultLanguage, "\"EN\"", "configuration.value.not_allowed")]
    [InlineData(ConfigurationSettings.DateFormat, "\"yyyy-MM-dd\"", null)]
    [InlineData(ConfigurationSettings.TimeZone, "\"Asia/Riyadh\"", null)]
    [InlineData(ConfigurationSettings.TimeZone, "\"Europe/London\"", null)]
    [InlineData(ConfigurationSettings.TimeZone, "\"Mars/Olympus\"", "configuration.value.invalid_type")]
    [InlineData(ConfigurationSettings.TimeZone, "\"Arab Standard Time\"", "configuration.value.invalid_type")]
    [InlineData(ConfigurationSettings.SupportEmail, "\"help@school.sa\"", null)]
    [InlineData(ConfigurationSettings.SupportEmail, "null", null)]
    [InlineData(ConfigurationSettings.SupportEmail, "\"not-an-email\"", "configuration.value.invalid_type")]
    [InlineData(ConfigurationSettings.SupportEmail, "\" help@school.sa\"", "configuration.value.invalid_type")]
    [InlineData(ConfigurationSettings.PlatformName, "\"\"", "configuration.value.required")]
    [InlineData(ConfigurationSettings.PlatformName, "42", "configuration.value.invalid_type")]
    public void Validates(string key, string json, string? expected) =>
        Assert.Equal(expected, SettingValueValidator.Validate(Catalog.Get(key), JsonElement.Parse(json))?.Code);

    [Fact]
    public void TooLong_CarriesTheLimit()
    {
        SharedKernel.Error? error = SettingValueValidator.Validate(
            Catalog.Get(ConfigurationSettings.PlatformName), JsonSerializer.SerializeToElement(new string('x', 101)));

        Assert.Equal("configuration.value.too_long", error?.Code);
        Assert.Equal(100, error!.Extensions!["max"]);
    }

    [Fact]
    public void OutOfRange_CarriesTheBounds()
    {
        SharedKernel.Error? error = SettingValueValidator.Validate(
            Catalog.Get(IdentitySettings.LockoutMaxFailedAttempts), JsonSerializer.SerializeToElement(2));

        Assert.Equal(3m, error!.Extensions!["min"]);
        Assert.Equal(20m, error.Extensions["max"]);
    }
}
