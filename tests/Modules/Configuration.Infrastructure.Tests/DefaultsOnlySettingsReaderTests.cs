using Configuration.Contracts.Settings;
using Configuration.Infrastructure.Settings;
using Identity.Contracts;

namespace Configuration.Infrastructure.Tests;

public class DefaultsOnlySettingsReaderTests
{
    [Theory]
    [InlineData(IdentitySettings.PasswordMinLength, 8)]
    [InlineData(IdentitySettings.LockoutMaxFailedAttempts, 5)]
    [InlineData(IdentitySettings.LockoutDurationMinutes, 15)]
    [InlineData(IdentitySettings.AccessTokenMinutes, 15)]
    [InlineData(IdentitySettings.IdleTimeoutMinutes, 60)]
    [InlineData(IdentitySettings.AbsoluteTimeoutHours, 12)]
    [InlineData(IdentitySettings.ActivityRetentionDays, 365)]
    public async Task IdentitySecuritySettings_ResolveToTheirDefaults(string key, int expected)
    {
        DefaultsOnlySettingsReader reader = new([new IdentitySettings()]);

        int value = await reader.GetEffectiveAsync<int>(key, SettingScope.ForBranch(Guid.CreateVersion7(), Guid.CreateVersion7()));

        Assert.Equal(expected, value);
    }

    [Fact]
    public async Task UndeclaredKey_Throws()
    {
        DefaultsOnlySettingsReader reader = new([new IdentitySettings()]);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => reader.GetEffectiveAsync<int>("security.unknown", SettingScope.Global));
    }

    [Fact]
    public void KeyDeclaredTwice_FailsStartUp() =>
        Assert.Throws<InvalidOperationException>(() => new DefaultsOnlySettingsReader([new IdentitySettings(), new IdentitySettings()]));
}
