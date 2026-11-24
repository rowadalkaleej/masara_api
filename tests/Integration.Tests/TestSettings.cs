using Configuration.Contracts.Settings;

namespace Integration.Tests;

/// <summary>
/// Definitions that only the test host declares, for rules release 1's real settings never exercise: a
/// restricted setting (overridable at a branch but editable only from the company) and a sensitive one
/// (decision D5). In the Documents category so they are easy to tell apart.
/// </summary>
internal sealed class TestSettings : ISettingDefinitionProvider
{
    public const string Restricted = "test.restricted";
    public const string Secret = "test.secret";

    public IEnumerable<SettingDefinitionSpec> GetDefinitions() =>
    [
        SettingDefinitionSpec.Boolean(Restricted, SettingCategory.Documents, @default: false,
            overridableAt: SettingLevels.CompanyAndBranch, editableFrom: SettingLevel.Company),
        SettingDefinitionSpec.Text(Secret, SettingCategory.Documents, null, maxLength: 200,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company, isSensitive: true),
    ];
}
