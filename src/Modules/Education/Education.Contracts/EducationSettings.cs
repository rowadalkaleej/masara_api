using Configuration.Contracts.Settings;

namespace Education.Contracts;

/// <summary>Settings the Education module owns (requirements §5).</summary>
public sealed class EducationSettings : ISettingDefinitionProvider
{
    public const string BranchTermsAllowed = "academic.branchTermsAllowed";
    public const string GroupDefaultCapacity = "education.groups.defaultCapacity";

    /// <summary>On: a teaching assignment outside the teacher's subjects and grades is refused; off: it is saved
    /// with a warning (teachers plan D5).</summary>
    public const string TeachingRequireSpecialization = "education.teaching.requireSpecialization";

    public IEnumerable<SettingDefinitionSpec> GetDefinitions() =>
    [
        SettingDefinitionSpec.Boolean(BranchTermsAllowed, SettingCategory.Academic, true,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company),
        SettingDefinitionSpec.Integer(GroupDefaultCapacity, SettingCategory.Academic, 8, min: 1, max: 100,
            overridableAt: SettingLevels.CompanyAndBranch, editableFrom: SettingLevel.Branch),
        SettingDefinitionSpec.Boolean(TeachingRequireSpecialization, SettingCategory.Academic, true,
            overridableAt: SettingLevels.Company, editableFrom: SettingLevel.Company),
    ];
}
