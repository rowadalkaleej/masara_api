namespace Diagnosis.Contracts;

/// <summary>Names other modules use for Diagnosis definitions. The type keys are what <c>IDefinitionDirectory</c>
/// returns for a category or a diagnosis, so Education can check its links (teacher diagnoses, group and programme
/// diagnosis categories) without referencing this module's tables.</summary>
public static class DiagnosisDefinitions
{
    public const string Category = "diagnosis.category";
    public const string Diagnosis = "diagnosis.diagnosis";

    /// <summary>Category levels go 1 to 3 (C1).</summary>
    public const int MaxCategoryLevel = 3;

    public static IReadOnlyList<string> Statuses { get; } = ["Draft", "Active", "Inactive"];

    public static IReadOnlyList<string> Natures { get; } = ["Clinical", "SchoolConcern"];

    public static IReadOnlyList<string> ClassificationSystems { get; } = ["ICD10", "ICD11", "DSM5TR", "Other"];
}
