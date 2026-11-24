using BuildingBlocks.Definitions;

namespace Education.Contracts;

/// <summary>
/// The Education module's company-level definition types (requirements §2.3–2.7, D10), handled by the shared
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
    public const string FacilityType = "education.facility_type";
    public const string GroupType = "education.group_type";

    // Catalog types programs and groups link to. Literals: Education does not reference Catalog.
    public const string CatalogDomain = "catalog.domain";
    public const string CatalogSpecialization = "catalog.specialization";

    public static IReadOnlyList<string> DurationUnits { get; } = ["Weeks", "Months", "Years"];

    public static DefinitionTypeRegistry Registry { get; } = new("education",
    [
        Spec(Stage, "stages") with
        {
            Ordered = true,
            Attributes = [AttributeSpec.Whole("ageMinMonths", 0, 360), AttributeSpec.Whole("ageMaxMonths", 0, 360)],
        },
        Spec(Grade, "grades") with { Ordered = true, ParentTypes = [Stage], ParentRequired = true },
        Spec(Subject, "subjects"),
        Spec(Program, "programs") with
        {
            Attributes =
            [
                AttributeSpec.Localized("objectives", maxLength: 4000),
                AttributeSpec.Localized("eligibility", maxLength: 4000),
                AttributeSpec.Duration("duration", DurationUnits, 1, 120),
            ],
            Links =
            [
                LinkSpec.To("stages", Stage), LinkSpec.To("grades", Grade), LinkSpec.To("subjects", Subject),
                LinkSpec.To("domains", CatalogDomain), LinkSpec.To("specializations", CatalogSpecialization),
            ],
        },
        Spec(FacilityType, "facility-types") with { Ordered = true },
        Spec(GroupType, "group-types") with { Ordered = true, Attributes = [AttributeSpec.Bool("isPrimary")] },
    ]);

    private static DefinitionTypeSpec Spec(string key, string segment) =>
        new(key, segment, EducationPermissions.StructureView, EducationPermissions.StructureManage);
}
