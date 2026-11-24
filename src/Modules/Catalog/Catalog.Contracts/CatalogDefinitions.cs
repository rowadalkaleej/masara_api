using BuildingBlocks.Definitions;

namespace Catalog.Contracts;

/// <summary>
/// The Catalog module's definition types (requirements §3), handled by the shared definition engine. The class is
/// also the module marker of the engine's messages (<c>ListDefinitionsQuery&lt;CatalogDefinitions&gt;</c>).
/// </summary>
public sealed class CatalogDefinitions
{
    private CatalogDefinitions()
    {
    }

    public const string DiagnosisCategory = "catalog.diagnosis_category";
    public const string Diagnosis = "catalog.diagnosis";
    public const string SupportLevel = "catalog.support_level";
    public const string Specialization = "catalog.specialization";
    public const string Domain = "catalog.domain";
    public const string SkillCategory = "catalog.skill_category";
    public const string DevelopmentalLevel = "catalog.developmental_level";
    public const string EvaluationScale = "catalog.evaluation_scale";
    public const string MeasurementMethod = "catalog.measurement_method";
    public const string Skill = "catalog.skill";
    public const string AssessmentType = "catalog.assessment_type";
    public const string PlanType = "catalog.plan_type";
    public const string InterventionType = "catalog.intervention_type";
    public const string TeachingStrategy = "catalog.teaching_strategy";
    public const string AssistiveToolCategory = "catalog.assistive_tool_category";
    public const string AssistiveTool = "catalog.assistive_tool";

    // Education types referenced by skills. Kept as literals: Catalog does not reference Education.
    public const string EducationSubject = "education.subject";
    public const string EducationGrade = "education.grade";

    public static IReadOnlyList<string> ClassificationSystems { get; } = ["None", "ICD10", "ICD11", "DSM5TR", "Other"];
    public static IReadOnlyList<string> Dimensions { get; } = ["Achievement", "Independence"];

    public static IReadOnlyList<string> MeasurementKinds { get; } =
        ["AchievementLevel", "IndependenceLevel", "Percentage", "Frequency", "Duration", "TrialBased", "Binary", "NumericalRating", "TaskCompletion", "ResponseTime"];

    /// <summary>Kinds whose results are a level of an evaluation scale (the scale is required for them, forbidden otherwise).</summary>
    public static IReadOnlyList<string> ScaleKinds { get; } = ["AchievementLevel", "IndependenceLevel", "Binary", "NumericalRating"];

    public static IReadOnlyList<string> Units { get; } = ["Seconds", "Minutes", "Count", "Percent", "Steps", "Trials"];
    public static IReadOnlyList<string> ResponseModes { get; } = ["Verbal", "Sign", "AAC", "PictureExchange", "Gesture", "Pointing", "Written", "Typing", "Other"];
    public static IReadOnlyList<string> AssessmentNatures { get; } = ["FormalDiagnostic", "Educational"];
    public static IReadOnlyList<string> PlanRoles { get; } = ["Overarching", "Component"];
    public static IReadOnlyList<string> DeliveryMethods { get; } = ["Individual", "Group", "Both"];
    public static IReadOnlyList<string> PeriodUnits { get; } = ["Weeks", "Months", "Years"];

    /// <summary>Scale level codes reserved for result states, never levels (v2:BR-018, FR-SEC-091).</summary>
    public static IReadOnlyList<string> ReservedLevelCodes { get; } = ["NOT_ASSESSED", "NA"];

    public static DefinitionTypeRegistry Registry { get; } = new("catalog",
    [
        Spec(DiagnosisCategory, "diagnosis-categories", CatalogPermissions.DiagnosesManage) with
        {
            Ordered = true, ParentTypes = [DiagnosisCategory], MaxDepth = 3,
        },
        Spec(Diagnosis, "diagnoses", CatalogPermissions.DiagnosesManage) with
        {
            ParentTypes = [DiagnosisCategory], ParentRequired = true,
            Attributes =
            [
                AttributeSpec.OneOf("classificationSystem", ClassificationSystems, required: true),
                AttributeSpec.Text("classificationSystemOther", 100),
                AttributeSpec.Text("classificationCode", 20),
            ],
            FilterAttributes = ["classificationSystem"],
        },
        Spec(SupportLevel, "support-levels", CatalogPermissions.MeasurementManage) with { Ordered = true },
        Spec(Specialization, "specializations", CatalogPermissions.ServicesManage),
        Spec(Domain, "domains", CatalogPermissions.DevelopmentManage) with
        {
            Ordered = true,
            Attributes = [AttributeSpec.Localized("scope")],
        },
        Spec(SkillCategory, "skill-categories", CatalogPermissions.DevelopmentManage) with
        {
            Ordered = true, ParentTypes = [Domain, SkillCategory], ParentRequired = true, MaxDepth = 4,
        },
        Spec(DevelopmentalLevel, "developmental-levels", CatalogPermissions.DevelopmentManage) with
        {
            Ordered = true, ParentTypes = [Domain], ParentRequired = true,
            Attributes = [AttributeSpec.Localized("expectedAbilities")],
            Links = [LinkSpec.To("recommendedSkills", Skill)],
        },
        Spec(EvaluationScale, "evaluation-scales", CatalogPermissions.MeasurementManage) with
        {
            Revisioned = true,
            Attributes = [AttributeSpec.OneOf("dimension", Dimensions, required: true), AttributeSpec.AnyJson("levels", required: true)],
            FilterAttributes = ["dimension"],
        },
        Spec(MeasurementMethod, "measurement-methods", CatalogPermissions.MeasurementManage) with
        {
            Attributes =
            [
                AttributeSpec.OneOf("kind", MeasurementKinds, required: true),
                AttributeSpec.OneOf("dimension", Dimensions),
                AttributeSpec.Ref("scale", EvaluationScale),
                AttributeSpec.OneOf("unit", Units),
                new AttributeSpec("min", AttributeKind.DecimalNumber),
                new AttributeSpec("max", AttributeKind.DecimalNumber),
            ],
            FilterAttributes = ["kind", "dimension", "scale"],
        },
        Spec(Skill, "skills", CatalogPermissions.DevelopmentManage) with
        {
            Ordered = true, Revisioned = true, ParentTypes = [SkillCategory], ParentRequired = true,
            Attributes =
            [
                AttributeSpec.Localized("observableBehavior", required: true),
                AttributeSpec.Ref("developmentalLevel", DevelopmentalLevel),
                AttributeSpec.Ref("subject", EducationSubject),
                AttributeSpec.Ref("gradeEquivalent", EducationGrade),
                AttributeSpec.AnyJson("mastery"),
                AttributeSpec.SetOf("responseModes", ResponseModes),
            ],
            Links = [LinkSpec.To("prerequisites", Skill), LinkSpec.To("methods", MeasurementMethod)],
            FilterAttributes = ["developmentalLevel", "subject", "gradeEquivalent", "responseModes"],
        },
        Spec(AssessmentType, "assessment-types", CatalogPermissions.ServicesManage) with
        {
            Attributes =
            [
                AttributeSpec.OneOf("nature", AssessmentNatures, required: true),
                AttributeSpec.Localized("purpose", required: true),
                AttributeSpec.Duration("frequency", PeriodUnits, 1, 120),
                AttributeSpec.Bool("onDemand"),
            ],
            Links =
            [
                LinkSpec.To("domains", Domain), LinkSpec.To("skillCategories", SkillCategory), LinkSpec.To("skills", Skill),
                LinkSpec.To("methods", MeasurementMethod), LinkSpec.To("scales", EvaluationScale), LinkSpec.To("specializations", Specialization),
            ],
            FilterAttributes = ["nature"],
        },
        Spec(PlanType, "plan-types", CatalogPermissions.ServicesManage) with
        {
            Attributes =
            [
                AttributeSpec.OneOf("role", PlanRoles, required: true),
                AttributeSpec.Duration("duration", PeriodUnits, 1, 120),
                AttributeSpec.Duration("reviewFrequency", PeriodUnits, 1, 120),
            ],
            Links =
            [
                LinkSpec.To("domains", Domain), LinkSpec.To("skillCategories", SkillCategory), LinkSpec.To("specializations", Specialization),
                LinkSpec.To("methods", MeasurementMethod), LinkSpec.To("interventions", InterventionType), LinkSpec.To("strategies", TeachingStrategy),
                LinkSpec.Inverse("assistiveTools", AssistiveTool, "planTypes"),
            ],
            FilterAttributes = ["role"],
        },
        Spec(InterventionType, "intervention-types", CatalogPermissions.ServicesManage) with
        {
            Attributes =
            [
                AttributeSpec.Localized("objectives", maxLength: 4000),
                AttributeSpec.OneOf("deliveryMethod", DeliveryMethods, required: true),
                AttributeSpec.Whole("sessionMinutes", 5, 240),
            ],
            Links =
            [
                LinkSpec.To("domains", Domain), LinkSpec.To("specializations", Specialization),
                LinkSpec.Inverse("planTypes", PlanType, "interventions"),
                LinkSpec.Inverse("assistiveTools", AssistiveTool, "interventionTypes"),
            ],
            FilterAttributes = ["deliveryMethod"],
        },
        Spec(TeachingStrategy, "teaching-strategies", CatalogPermissions.ServicesManage) with
        {
            Attributes = [AttributeSpec.Localized("objectives", maxLength: 4000), AttributeSpec.Localized("guidance", maxLength: 4000)],
            Links =
            [
                LinkSpec.To("domains", Domain), LinkSpec.To("skillCategories", SkillCategory), LinkSpec.To("skills", Skill),
                LinkSpec.Inverse("planTypes", PlanType, "strategies"),
            ],
        },
        Spec(AssistiveToolCategory, "assistive-tool-categories", CatalogPermissions.ServicesManage) with { Ordered = true },
        Spec(AssistiveTool, "assistive-tools", CatalogPermissions.ServicesManage) with
        {
            ParentTypes = [AssistiveToolCategory], ParentRequired = true,
            Attributes = [AttributeSpec.Localized("purpose"), AttributeSpec.Localized("guidance", maxLength: 4000)],
            Links = [LinkSpec.To("domains", Domain), LinkSpec.To("interventionTypes", InterventionType), LinkSpec.To("planTypes", PlanType)],
        },
    ]);

    private static DefinitionTypeSpec Spec(string key, string segment, string manage) =>
        new(key, segment, CatalogPermissions.View, manage) { ReviewPermission = CatalogPermissions.DefinitionsReview };
}
