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

    // Catalog types programs and groups link to. Literals: Education does not reference Catalog.
    public const string CatalogDomain = "catalog.domain";
    public const string CatalogSpecialization = "catalog.specialization";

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
                LinkSpec.To("domains", CatalogDomain), LinkSpec.To("specializations", CatalogSpecialization),
            ],
        },
    ]);

    private static DefinitionTypeSpec Spec(string key, string segment) =>
        new(key, segment, EducationPermissions.StructureView, EducationPermissions.StructureManage);
}
