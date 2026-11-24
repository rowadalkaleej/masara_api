using Configuration.Contracts.Settings;

namespace Catalog.Contracts;

/// <summary>Settings the Catalog module owns (requirements §5).</summary>
public sealed class CatalogSettings : ISettingDefinitionProvider
{
    public const string ShowReviewBadges = "catalog.showReviewBadges";

    public IEnumerable<SettingDefinitionSpec> GetDefinitions() =>
    [
        SettingDefinitionSpec.Boolean(ShowReviewBadges, SettingCategory.SpecialEducation, true,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company),
    ];
}
