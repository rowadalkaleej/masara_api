namespace Configuration.Contracts.Settings;

/// <summary>Groups settings on the settings screens (BRD §6.2).</summary>
public enum SettingCategory
{
    General,
    Localization,
    Branding,
    Security,
    Notifications,
    Academic,
    Attendance,
    StudentManagement,
    SpecialEducation,
    Documents,
}

/// <summary>A level in the Global → Company → Branch hierarchy.</summary>
public enum SettingLevel
{
    Global = 0,
    Company = 1,
    Branch = 2,
}

/// <summary>Where a setting may be overridden below Global.</summary>
[Flags]
public enum SettingLevels
{
    None = 0,
    Company = 1,
    Branch = 2,
    CompanyAndBranch = Company | Branch,
}

// The value-type names are the domain vocabulary (they appear in definitions, the API and the UI), so
// CA1720 ("identifier contains type name") does not apply here.
#pragma warning disable CA1720
public enum SettingValueType
{
    String,
    Text,
    Integer,
    Decimal,
    Boolean,
    Enum,
    Time,
    Date,
    Color,
    Url,
    Email,
    TimeZone,
    Language,
    Json,
}
#pragma warning restore CA1720
