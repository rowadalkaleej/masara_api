using System.Text.Json;

namespace Configuration.Contracts.Settings;

/// <summary>
/// A setting declared in code by the module that reads it. Configuration syncs every registered
/// definition into its tables on start-up, so definitions are versioned with the code that uses them.
/// </summary>
public sealed record SettingDefinitionSpec(
    string Key,
    SettingCategory Category,
    SettingValueType ValueType,
    JsonElement DefaultValue,
    SettingLevels OverridableAt,
    SettingLevel EditableFrom,
    decimal? Min = null,
    decimal? Max = null,
    IReadOnlyList<string>? AllowedValues = null,
    bool IsSensitive = false)
{
    public string LabelKey => "settings." + Key;

#pragma warning disable CA1720 // named after SettingValueType.Integer, see SettingEnums.cs
    public static SettingDefinitionSpec Integer(
        string key,
        SettingCategory category,
        int @default,
        int? min = null,
        int? max = null,
        SettingLevels overridableAt = SettingLevels.None,
        SettingLevel editableFrom = SettingLevel.Global) =>
        new(key, category, SettingValueType.Integer, JsonSerializer.SerializeToElement(@default), overridableAt,
            editableFrom, min, max);
#pragma warning restore CA1720
}
