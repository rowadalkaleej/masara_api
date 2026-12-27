using BuildingBlocks.Definitions;
using A = Catalog.Contracts.CatalogAttributes;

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
    public const string TeachingStrategy = "catalog.teaching_strategy";
    public const string AssistiveToolCategory = "catalog.assistive_tool_category";
    public const string AssistiveTool = "catalog.assistive_tool";

    // The special education catalog (masara_docs issue 48).
    public const string MedicalCategory = "catalog.medical_category";
    public const string MedicalDiagnosis = "catalog.medical_diagnosis";
    public const string Discipline = "catalog.discipline";
    public const string SkillArea = "catalog.skill_area";
    public const string SkillItem = "catalog.skill_item";
    public const string RatingMeaning = "catalog.rating_meaning";
    public const string Service = "catalog.service";
    public const string Accommodation = "catalog.accommodation";
    public const string Tool = "catalog.tool";
    public const string Goal = "catalog.goal";
    public const string Objective = "catalog.objective";
    public const string SessionForm = "catalog.session_form";
    public const string AgeRange = "catalog.age_range";
    public const string IepTemplate = "catalog.iep_template";
    public const string Checklist = "catalog.checklist";

    /// <summary>The code of the Academic domain, the only one whose goals name a subject. Codes never change.</summary>
    public const string AcademicDomainCode = "ACD";

    /// <summary>The code of the standard template: the seeded one every IEP falls back on, always active and for every
    /// age.</summary>
    public const string StandardTemplateCode = "STANDARD";

    public const string RatingType = "Rating";
    public const string PercentCorrectType = "PercentCorrect";

    /// <summary>How progress on an objective is measured: rated 0 to 10, a quantity, or the percent answered correctly.</summary>
    public static IReadOnlyList<string> MeasurementTypes { get; } = [RatingType, QuantityType, PercentCorrectType];

    /// <summary>The link set of an objective: what a weak point finds its objectives by.</summary>
    public const string SkillItemLinks = "skillItems";

    /// <summary>The link set of every kind that can be linked to Age ranges. An entry linked to none fits every age.</summary>
    public const string AgeRangeLinks = "ageRanges";

    // Education types referenced by skills. Kept as literals: Catalog does not reference Education.
    public const string EducationSubject = "education.subject";
    public const string EducationGrade = "education.grade";

    public static IReadOnlyList<string> Dimensions { get; } = ["Achievement", "Independence"];

    public static IReadOnlyList<string> MeasurementKinds { get; } =
        ["AchievementLevel", "IndependenceLevel", "Percentage", "Frequency", "Duration", "TrialBased", "Binary", "NumericalRating", "TaskCompletion", "ResponseTime"];

    /// <summary>Kinds whose results are a level of an evaluation scale (the scale is required for them, forbidden otherwise).</summary>
    public static IReadOnlyList<string> ScaleKinds { get; } = ["AchievementLevel", "IndependenceLevel", "Binary", "NumericalRating"];

    public static IReadOnlyList<string> Units { get; } = ["Seconds", "Minutes", "Count", "Percent", "Steps", "Trials"];
    public static IReadOnlyList<string> ResponseModes { get; } = ["Verbal", "Sign", "AAC", "PictureExchange", "Gesture", "Pointing", "Written", "Typing", "Other"];
    public static IReadOnlyList<string> AssessmentNatures { get; } = ["FormalDiagnostic", "Educational"];
    public static IReadOnlyList<string> PlanRoles { get; } = ["Overarching", "Component"];
    public static IReadOnlyList<string> ServiceModes { get; } = ["Individual", "Group", "Both"];
    public static IReadOnlyList<string> PeriodUnits { get; } = ["Weeks", "Months", "Years"];

    /// <summary>What an accommodation changes.</summary>
    public static IReadOnlyList<string> AccommodationTypes { get; } =
        ["Curriculum", "TeachingMethod", "ClassroomEnvironment", "Homework", "Tests", "AssistiveTechnology"];

    /// <summary>How a skill item is measured: rated 0 to 10, a number with a unit, a target and a direction, or yes or no.</summary>
    public static IReadOnlyList<string> SkillItemTypes { get; } = ["Rating", QuantityType, YesNoType];

    public const string QuantityType = "Quantity";
    public const string YesNoType = "YesNo";
    public const string HigherIsBetter = "HigherIsBetter";
    public static IReadOnlyList<string> Directions { get; } = [HigherIsBetter, "LowerIsBetter"];

    /// <summary>When a question of a session form is shown.</summary>
    public static IReadOnlyList<string> QuestionTimings { get; } = ["BeforeSession", "DuringOrAfterSession"];

    /// <summary>The kind of file a required attachment of a session form asks for.</summary>
    public static IReadOnlyList<string> FileKinds { get; } = ["Audio", "Video", "Photo", "ReportFile"];

    /// <summary>How long an IEP is by its template: to the end of the branch's current academic year, or a number of months.</summary>
    public static IReadOnlyList<string> IepLengths { get; } = ["EndOfAcademicYear", LengthInMonths];

    public const string LengthInMonths = "Months";

    /// <summary>An optional section of an IEP: hidden until someone adds it, shown, or required before activation.</summary>
    public static IReadOnlyList<string> SectionStates { get; } = ["Hidden", "Shown", "Required"];

    /// <summary>The parts of an IEP that are shown to the guardian or not.</summary>
    public static IReadOnlyList<string> GuardianParts { get; } =
    [
        "GoalsAndObjectives", "Services", "Accommodations", "Progress", "Placement", "SupportServices", "TransitionPlan", "FamilyRole",
        "SessionDetailsAndNotes", "PhotosVideosAndFiles", "BehaviourPlan", "MedicalInformation", "PresentLevel", "FamilyPriorities", "StudentViews",
    ];

    /// <summary>The scale of a rated skill item. The rating meanings cover it without a gap.</summary>
    public const int LowestRating = 0;
    public const int HighestRating = 10;

    /// <summary>The entry kinds that can be in the standard set, in the order of its page. A new kind is added here.</summary>
    public static IReadOnlyList<string> StandardSetKinds { get; } = [Discipline, SkillItem, Service, Accommodation, Tool, SessionForm];

    /// <summary>A sanity limit on ages (100 years), not a rule about whom the school serves.</summary>
    public const int MaxAgeMonths = 1200;

    /// <summary>A sanity limit on the periods of an IEP template.</summary>
    private const int MaxDays = 365;

    // Sanity limits on a service, not a rule about how much of it a student gets.
    public const int MaxSessionsPerWeek = 50;
    public const int MinSessionMinutes = 5;
    public const int MaxSessionMinutes = 240;

    /// <summary>Scale level codes reserved for result states, never levels (v2:BR-018, FR-SEC-091).</summary>
    public static IReadOnlyList<string> ReservedLevelCodes { get; } = ["NOT_ASSESSED", "NA"];

    public static DefinitionTypeRegistry Registry { get; } = new("catalog",
    [
        Spec(SupportLevel, "support-levels", CatalogPermissions.MeasurementManage) with { Ordered = true },
        Spec(Specialization, "specializations", CatalogPermissions.ServicesManage),
        // Skill areas and goals sit under the domains, so only the special education catalog's maintainer edits them.
        SpecialEducation(Domain, "domains") with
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
                LinkSpec.To("methods", MeasurementMethod), LinkSpec.To("interventions", Service), LinkSpec.To("strategies", TeachingStrategy),
                LinkSpec.Inverse("assistiveTools", AssistiveTool, "planTypes"),
            ],
            FilterAttributes = ["role"],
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
            Links = [LinkSpec.To("domains", Domain), LinkSpec.To("interventionTypes", Service), LinkSpec.To("planTypes", PlanType)],
        },
        SpecialEducation(MedicalCategory, "medical-categories") with { Links = MedicalLinks },
        SpecialEducation(MedicalDiagnosis, "medical-diagnoses") with
        {
            ParentTypes = [MedicalCategory], ParentRequired = true,
            Attributes =
            [
                AttributeSpec.Text("icd10", ReferenceCodesMaxLength),
                AttributeSpec.Text("icd11", ReferenceCodesMaxLength),
                AttributeSpec.Text("dsm5Tr", ReferenceCodesMaxLength),
                AttributeSpec.AnyJson("subtypes"),
                AttributeSpec.Bool("usesSeverity"),
            ],
            Links = MedicalLinks,
        },
        SpecialEducation(Discipline, "disciplines"),
        SpecialEducation(SkillArea, "skill-areas") with { ParentTypes = [Domain], ParentRequired = true },
        SpecialEducation(SkillItem, "skill-items") with
        {
            ParentTypes = [SkillArea], ParentRequired = true,
            Attributes =
            [
                AttributeSpec.OneOf(A.Type, SkillItemTypes, required: true),
                AttributeSpec.Ref(A.Discipline, Discipline, required: true),
                AttributeSpec.Localized(A.Unit, maxLength: 50),
                new AttributeSpec(A.Target, AttributeKind.DecimalNumber) { Min = 0 },
                AttributeSpec.OneOf(A.Direction, Directions),
                AttributeSpec.Whole(A.AgeFromMonths, 0, MaxAgeMonths),
                AttributeSpec.Whole(A.AgeToMonths, 0, MaxAgeMonths),
            ],
            FilterAttributes = [A.Type, A.Discipline],
        },
        // Always active and never deleted: the 0 to 10 scale has no missing part.
        SpecialEducation(RatingMeaning, "rating-meanings") with
        {
            HasStatusRoutes = false, HasDeleteRoute = false,
            Attributes = [AttributeSpec.Whole(A.From, LowestRating, HighestRating), AttributeSpec.Whole(A.To, LowestRating, HighestRating)],
        },
        // The defaults pre-fill the service in an IEP. A support service given without sessions has none. "Group" only says
        // that it can be given to a group.
        SpecialEducation(Service, "services") with
        {
            Attributes =
            [
                AttributeSpec.OneOf(A.Mode, ServiceModes, required: true),
                AttributeSpec.Whole(A.SessionMinutes, MinSessionMinutes, MaxSessionMinutes),
                AttributeSpec.Whole(A.SessionsPerWeek, 1, MaxSessionsPerWeek),
            ],
            // The same rows as the "interventions" of a plan type and the "interventionTypes" of an assistive tool.
            Links =
            [
                LinkSpec.Inverse("planTypes", PlanType, "interventions"),
                LinkSpec.Inverse("assistiveTools", AssistiveTool, "interventionTypes"),
                ToAgeRanges,
            ],
            FilterAttributes = [A.Mode],
        },
        SpecialEducation(Accommodation, "accommodations") with
        {
            Attributes = [AttributeSpec.OneOf(A.Type, AccommodationTypes, required: true)],
            Links = [ToAgeRanges],
            FilterAttributes = [A.Type],
        },
        // A standardised test, used in the section of its discipline. Its score is evidence, so it has no skill items.
        SpecialEducation(Tool, "tools") with
        {
            Attributes = [AttributeSpec.Ref(A.Discipline, Discipline, required: true)],
            FilterAttributes = [A.Discipline],
        },
        SpecialEducation(Goal, "goals") with
        {
            ParentTypes = [Domain], ParentRequired = true, HasUniqueNames = false,
            // The skill area is set on a goal that comes from a checklist.
            Attributes = [AttributeSpec.Ref(A.Subject, EducationSubject), AttributeSpec.Ref(A.SkillArea, SkillArea)],
            Links = [ToAgeRanges],
            FilterAttributes = [A.Subject, A.SkillArea],
        },
        // The name of an objective is its performance: what the student does.
        SpecialEducation(Objective, "objectives") with
        {
            ParentTypes = [Goal], ParentRequired = true, HasUniqueNames = false,
            Attributes =
            [
                AttributeSpec.Localized(A.Condition, required: true),
                AttributeSpec.Localized(A.Criterion, required: true),
                AttributeSpec.OneOf(A.MeasurementType, MeasurementTypes),
                new AttributeSpec(A.Target, AttributeKind.DecimalNumber) { Min = 0 },
                AttributeSpec.AnyJson(A.MasteryRule),
                AttributeSpec.Ref(A.SuggestedStrategy, TeachingStrategy),
                AttributeSpec.Localized(A.SuggestedFamilyActivity),
            ],
            Links = [LinkSpec.To(SkillItemLinks, SkillItem), ToAgeRanges],
            FilterAttributes = [A.MeasurementType],
        },
        // The one form without a discipline is the shared default form.
        SpecialEducation(SessionForm, "session-forms") with
        {
            Attributes =
            [
                AttributeSpec.Ref(A.Discipline, Discipline),
                // The one place this link is stored: the page of the category or diagnosis reads it and edits it here.
                AttributeSpec.Ref(A.Category, MedicalCategory) with { MayBeInactive = true },
                AttributeSpec.Ref(A.Diagnosis, MedicalDiagnosis) with { MayBeInactive = true },
                AttributeSpec.AnyJson(A.Questions),
                AttributeSpec.AnyJson(A.RequiredAttachments),
            ],
            Links = [ToAgeRanges],
            FilterAttributes = [A.Discipline, A.Category, A.Diagnosis],
        },
        // From the first month up to the end, which is the first month of the next range when the two touch.
        SpecialEducation(AgeRange, "age-ranges") with
        {
            Attributes =
            [
                AttributeSpec.Whole(A.StartMonths, 0, MaxAgeMonths, required: true),
                AttributeSpec.Whole(A.EndMonths, 0, MaxAgeMonths, required: true),
            ],
        },
        // What a new IEP starts with, never its content: goals, services, placement and session counts come from the diagnosis.
        SpecialEducation(IepTemplate, "iep-templates") with
        {
            Attributes =
            [
                AttributeSpec.OneOf(A.Length, IepLengths, required: true),
                AttributeSpec.Whole(A.LengthMonths, 1, 60),
                AttributeSpec.Whole("noticeDays", 0, MaxDays, required: true),
                AttributeSpec.Whole("graceDays", 0, MaxDays, required: true),
                AttributeSpec.OneOf("behaviourPlan", SectionStates, required: true),
                AttributeSpec.OneOf("transitionPlan", SectionStates, required: true),
                AttributeSpec.OneOf("familyRole", SectionStates, required: true),
                AttributeSpec.OneOf("consultation", SectionStates, required: true),
                // Left out, the rule is off. No setting of the school stands behind them.
                AttributeSpec.Whole("sessionsWithoutImprovement", 1, 100),
                AttributeSpec.Whole("daysWithoutSession", 1, MaxDays),
                AttributeSpec.Whole("followUpCheckDays", 1, MaxDays),
                AttributeSpec.AnyJson(A.MasteryRule, required: true),
                AttributeSpec.SetOf(A.GuardianSees, GuardianParts),
                AttributeSpec.Localized("whenToUse", maxLength: 500),
            ],
            Links = [ToAgeRanges],
        },
        // Read and saved with its items, by its own routes. It says what the student does and never how delayed they are.
        SpecialEducation(Checklist, "checklists") with
        {
            HasEntryRoutes = false,
            Attributes = [AttributeSpec.Ref(A.Discipline, Discipline, required: true), AttributeSpec.AnyJson(A.MasteryRule, required: true)],
            Links = [ToAgeRanges],
            FilterAttributes = [A.Discipline],
        },
    ]);

    /// <summary>In the <c>Links</c> of a kind, this is all it takes to link its entries to Age ranges: the form, the list, the
    /// offer, the page of the range and its "in use" follow.</summary>
    private static LinkSpec ToAgeRanges => LinkSpec.To(AgeRangeLinks, AgeRange) with { InLists = true };

    /// <summary>What a medical category or diagnosis is linked to: the specializations its care team needs, and the entries
    /// offered to its students. A link adds nothing to a student's record.</summary>
    private static IReadOnlyList<LinkSpec> MedicalLinks =>
    [
        LinkSpec.To("requiredSpecializations", Specialization),
        LinkSpec.To("disciplines", Discipline),
        LinkSpec.To("skillItems", SkillItem),
        LinkSpec.To("tools", Tool),
        LinkSpec.To("services", Service),
        LinkSpec.To("accommodations", Accommodation),
    ];

    /// <summary>The entry kinds a category or diagnosis is linked to, in the order of its page. A session form names its
    /// category or diagnosis itself, so it is a kind here and not a link set above.</summary>
    public static IReadOnlyList<string> MedicalLinkKinds { get; } = [.. MedicalLinks.Select(l => l.TargetType), SessionForm];

    /// <summary>A diagnosis may match several codes of one system, written in one text ("F84.0, F84.1").</summary>
    private const int ReferenceCodesMaxLength = 200;

    /// <summary>An entry kind of the special education catalog. Every kind made here has the same life: a maintainer
    /// deactivates and reactivates an entry, deletes one that nothing uses, and marks a seeded or loaded one reviewed.</summary>
    private static DefinitionTypeSpec SpecialEducation(string key, string segment) =>
        new(key, segment, CatalogPermissions.View, CatalogPermissions.SpecialEducationManage)
        {
            ReviewPermission = CatalogPermissions.SpecialEducationManage, ReviewsImportsOnly = true,
        };

    /// <summary>A list that administrators maintain too. Only the Head Supervisor deletes from it.</summary>
    private static DefinitionTypeSpec Spec(string key, string segment, string manage) =>
        new(key, segment, CatalogPermissions.View, manage)
        {
            ReviewPermission = CatalogPermissions.DefinitionsReview, DeletePermission = CatalogPermissions.SpecialEducationManage,
        };
}
