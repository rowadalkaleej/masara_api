using Configuration.Contracts.Settings;

namespace Configuration.Contracts;

/// <summary>
/// The General and Localization settings Configuration owns (release 1). No <c>branding.*</c> keys yet
/// (decision D2). Keys are constants so a typo is a compile error.
/// </summary>
public sealed class ConfigurationSettings : ISettingDefinitionProvider
{
    public const string PlatformName = "general.platformName";
    public const string SupportEmail = "general.supportEmail";
    public const string DefaultLanguage = "localization.defaultLanguage";
    public const string TimeZone = "localization.timeZone";
    public const string DateFormat = "localization.dateFormat";
    public const string Calendar = "localization.calendar";
    public const string WeekStartDay = "localization.weekStartDay";

    public static IReadOnlyList<string> DateFormats { get; } = ["dd/MM/yyyy", "yyyy-MM-dd", "MM/dd/yyyy"];

    public static IReadOnlyList<string> Calendars { get; } = ["gregorian", "hijri"];

    public static IReadOnlyList<string> WeekStartDays { get; } = ["saturday", "sunday", "monday"];

    /// <summary>Owned by Catalog, whose contracts reference this project. A key no module defines fails when it is read.</summary>
    private const string CatalogShowReviewBadges = "catalog.showReviewBadges";

    /// <summary>The keys any signed-in user may read for their scope (the web shell's language, time zone and
    /// date display, and whether entries are marked "not reviewed"). Nothing sensitive and nothing administrative.</summary>
    public static IReadOnlyList<string> ShellKeys { get; } = [DefaultLanguage, TimeZone, DateFormat, Calendar, WeekStartDay, CatalogShowReviewBadges];

    private const SettingLevels Below = SettingLevels.Branch;

    public IEnumerable<SettingDefinitionSpec> GetDefinitions() =>
    [
        SettingDefinitionSpec.Text(PlatformName, SettingCategory.General, "Masara", maxLength: 100),
        SettingDefinitionSpec.Email(SupportEmail, SettingCategory.General, null),
        SettingDefinitionSpec.Language(DefaultLanguage, SettingCategory.Localization, "ar",
            overridableAt: Below, editableFrom: SettingLevel.Branch),
        SettingDefinitionSpec.TimeZone(TimeZone, SettingCategory.Localization, "Asia/Riyadh",
            overridableAt: Below, editableFrom: SettingLevel.Branch),
        SettingDefinitionSpec.Enum(DateFormat, SettingCategory.Localization, "dd/MM/yyyy", DateFormats,
            overridableAt: Below, editableFrom: SettingLevel.Branch),
        SettingDefinitionSpec.Enum(Calendar, SettingCategory.Localization, "gregorian", Calendars,
            overridableAt: Below, editableFrom: SettingLevel.Branch),
        SettingDefinitionSpec.Enum(WeekStartDay, SettingCategory.Localization, "sunday", WeekStartDays,
            overridableAt: Below, editableFrom: SettingLevel.Branch),
    ];
}
