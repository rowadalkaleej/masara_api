using System.Text.Json;

namespace Configuration.Contracts.Settings;

/// <summary>
/// A setting declared in code by the module that reads it. Configuration syncs every registered
/// definition into its tables on start-up, so definitions are versioned with the code that uses them.
/// A definition with no default (<see cref="JsonValueKind.Null"/>) is optional: it resolves to null until a
/// value is stored.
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
    bool IsSensitive = false,
    int? MaxLength = null)
{
    public string LabelKey => "settings." + Key;

    private static readonly JsonElement NoDefault = JsonSerializer.SerializeToElement<object?>(null);

#pragma warning disable CA1720 // named after SettingValueType, see SettingEnums.cs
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

    public static SettingDefinitionSpec Text(
        string key,
        SettingCategory category,
        string? @default,
        int maxLength,
        SettingLevels overridableAt = SettingLevels.None,
        SettingLevel editableFrom = SettingLevel.Global,
        bool isSensitive = false) =>
        new(key, category, SettingValueType.String, Json(@default), overridableAt, editableFrom,
            IsSensitive: isSensitive, MaxLength: maxLength);

    public static SettingDefinitionSpec Enum(
        string key,
        SettingCategory category,
        string @default,
        IReadOnlyList<string> allowed,
        SettingLevels overridableAt = SettingLevels.None,
        SettingLevel editableFrom = SettingLevel.Global) =>
        new(key, category, SettingValueType.Enum, Json(@default), overridableAt, editableFrom, AllowedValues: allowed);

    public static SettingDefinitionSpec Boolean(
        string key,
        SettingCategory category,
        bool @default,
        SettingLevels overridableAt = SettingLevels.None,
        SettingLevel editableFrom = SettingLevel.Global) =>
        new(key, category, SettingValueType.Boolean, JsonSerializer.SerializeToElement(@default), overridableAt, editableFrom);
#pragma warning restore CA1720

    public static SettingDefinitionSpec Email(
        string key,
        SettingCategory category,
        string? @default,
        SettingLevels overridableAt = SettingLevels.None,
        SettingLevel editableFrom = SettingLevel.Global) =>
        new(key, category, SettingValueType.Email, Json(@default), overridableAt, editableFrom, MaxLength: 256);

    public static SettingDefinitionSpec TimeZone(
        string key,
        SettingCategory category,
        string @default,
        SettingLevels overridableAt = SettingLevels.None,
        SettingLevel editableFrom = SettingLevel.Global) =>
        new(key, category, SettingValueType.TimeZone, Json(@default), overridableAt, editableFrom);

    /// <summary>A UI language; release 1 supports Arabic and English.</summary>
    public static SettingDefinitionSpec Language(
        string key,
        SettingCategory category,
        string @default,
        SettingLevels overridableAt = SettingLevels.None,
        SettingLevel editableFrom = SettingLevel.Global) =>
        new(key, category, SettingValueType.Language, Json(@default), overridableAt, editableFrom,
            AllowedValues: SupportedLanguages);

    /// <summary>The UI languages of release 1.</summary>
    public static IReadOnlyList<string> SupportedLanguages { get; } = ["ar", "en"];

    private static JsonElement Json(string? value) => value is null ? NoDefault : JsonSerializer.SerializeToElement(value);
}
