namespace Catalog.Contracts;

/// <summary>The names of the extra fields of the special education kinds, as they are stored and sent. One name can be a field
/// of several kinds: <see cref="CatalogDefinitions.Registry"/> says which.</summary>
public static class CatalogAttributes
{
    public const string Type = "type";
    public const string Discipline = "discipline";
    public const string Category = "category";
    public const string Diagnosis = "diagnosis";
    public const string Subject = "subject";
    public const string SkillArea = "skillArea";

    // How a skill item is measured, and for which ages.
    public const string Unit = "unit";
    public const string Target = "target";
    public const string Direction = "direction";
    public const string AgeFromMonths = "ageFromMonths";
    public const string AgeToMonths = "ageToMonths";

    // A service: what it pre-fills in an IEP.
    public const string Mode = "mode";
    public const string SessionMinutes = "sessionMinutes";
    public const string SessionsPerWeek = "sessionsPerWeek";

    // An objective.
    public const string Condition = "condition";
    public const string Criterion = "criterion";
    public const string MeasurementType = "measurementType";
    public const string MasteryRule = "masteryRule";
    public const string SuggestedStrategy = "suggestedStrategy";
    public const string SuggestedFamilyActivity = "suggestedFamilyActivity";

    // A session form.
    public const string Questions = "questions";
    public const string RequiredAttachments = "requiredAttachments";

    // An Age range.
    public const string StartMonths = "startMonths";
    public const string EndMonths = "endMonths";

    // An IEP template.
    public const string Length = "length";
    public const string LengthMonths = "lengthMonths";
    public const string GuardianSees = "guardianSees";

    // A rating meaning.
    public const string From = "from";
    public const string To = "to";
}
