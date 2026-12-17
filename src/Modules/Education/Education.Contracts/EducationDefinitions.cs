using BuildingBlocks.Definitions;

namespace Education.Contracts;

/// <summary>
/// The Education module's global definition types (requirements §2.3–2.6), handled by the shared
/// definition engine; also the module marker of the engine's messages.
/// </summary>
public sealed class EducationDefinitions
{
    private EducationDefinitions()
    {
    }

    public const string Stage = "education.stage";
    public const string Grade = "education.grade";
    public const string Subject = "education.subject";
    public const string Program = "education.program";

    /// <summary>Professional specializations (Diagnosis v2 step 1, O2: moved from the Catalog).</summary>
    public const string Specialization = "education.specialization";

    // Diagnosis types teachers, programs and groups link to (Diagnosis v2 O2, O3). Literals: Education does not
    // reference Diagnosis; the shared definition directory answers them.
    public const string DiagnosisCategory = "diagnosis.category";
    public const string Diagnosis = "diagnosis.diagnosis";

    public static IReadOnlyList<string> DurationUnits { get; } = ["Weeks", "Months", "Years"];

    /// <summary>Students plan S14: A term averages, B weighted marks, C mastery levels.</summary>
    public static IReadOnlyList<string> ResultLayouts { get; } = ["TermAverages", "WeightedMarks", "MasteryLevels"];

    public static DefinitionTypeRegistry Registry { get; } = new("education",
    [
        Spec(Stage, "stages") with
        {
            Ordered = true,
            Attributes = [AttributeSpec.Whole("ageMinMonths", 0, 360), AttributeSpec.Whole("ageMaxMonths", 0, 360)],
        },
        Spec(Grade, "grades") with
        {
            Ordered = true, ParentTypes = [Stage], ParentRequired = true, Attributes = [AttributeSpec.OneOf("resultLayout", ResultLayouts)],
        },
        Spec(Subject, "subjects"),
        Spec(Specialization, "specializations") with { Ordered = true },
        Spec(Program, "programs") with
        {
            Attributes =
            [
                AttributeSpec.Localized("objectives", maxLength: 4000),
                AttributeSpec.Localized("eligibility", maxLength: 4000),
                AttributeSpec.Duration("duration", DurationUnits, 1, 120),
                AttributeSpec.OneOf("resultLayout", ResultLayouts),
            ],
            Links =
            [
                LinkSpec.To("stages", Stage), LinkSpec.To("grades", Grade), LinkSpec.To("subjects", Subject),
                LinkSpec.To("diagnosisCategories", DiagnosisCategory), LinkSpec.To("specializations", Specialization),
            ],
        },
    ]);

    private static DefinitionTypeSpec Spec(string key, string segment) =>
        new(key, segment, EducationPermissions.StructureView, EducationPermissions.StructureManage);
}
