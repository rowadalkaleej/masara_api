using System.Text.Json;
using Configuration.Contracts.Settings;

namespace Identity.Contracts;

/// <summary>
/// The security settings Identity reads (password policy, lockout, sessions, activity retention), with
/// the defaults and limits from the Configuration design. Keys are constants so a typo is a compile error.
/// </summary>
public sealed class IdentitySettings : ISettingDefinitionProvider
{
    public const string PasswordMinLength = "security.password.minLength";
    public const string LockoutMaxFailedAttempts = "security.lockout.maxFailedAttempts";
    public const string LockoutDurationMinutes = "security.lockout.durationMinutes";
    public const string AccessTokenMinutes = "security.session.accessTokenMinutes";
    public const string IdleTimeoutMinutes = "security.session.idleTimeoutMinutes";
    public const string AbsoluteTimeoutHours = "security.session.absoluteTimeoutHours";
    public const string ActivityRetentionDays = "security.activity.retentionDays";

    public IEnumerable<SettingDefinitionSpec> GetDefinitions() =>
    [
        SettingDefinitionSpec.Integer(PasswordMinLength, SettingCategory.Security, @default: 8, min: 8, max: 128,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company),
        SettingDefinitionSpec.Integer(LockoutMaxFailedAttempts, SettingCategory.Security, @default: 5, min: 3, max: 20,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company),
        SettingDefinitionSpec.Integer(LockoutDurationMinutes, SettingCategory.Security, @default: 15, min: 1, max: 1440,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company),
        SettingDefinitionSpec.Integer(AccessTokenMinutes, SettingCategory.Security, @default: 15, min: 5, max: 60),
        SettingDefinitionSpec.Integer(IdleTimeoutMinutes, SettingCategory.Security, @default: 60, min: 5, max: 1440,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company),
        SettingDefinitionSpec.Integer(AbsoluteTimeoutHours, SettingCategory.Security, @default: 12, min: 1, max: 720,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company),
        SettingDefinitionSpec.Integer(ActivityRetentionDays, SettingCategory.Security, @default: 365, min: 30, max: 3650),
    ];

    /// <summary>A session may not end on idle before it can end absolutely: hours × 60 ≥ minutes.</summary>
    public const string AbsoluteAtLeastIdleRule = "absoluteTimeoutAtLeastIdleTimeout";

    public IEnumerable<SettingRule> GetRules() =>
    [
        new(AbsoluteAtLeastIdleRule, [IdleTimeoutMinutes, AbsoluteTimeoutHours],
            static v => v[AbsoluteTimeoutHours].GetInt64() * 60 >= v[IdleTimeoutMinutes].GetInt64()),
    ];
}
