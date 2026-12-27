namespace Iep.Domain.Ieps;

/// <summary>Where the student mainly learns (glossary: Placement). Stored by name. The audit log shows the numbers, so a new one goes
/// last.</summary>
internal enum PlacementKind
{
    SpecialClass,
    ResourceRoom,
    PartialInclusion,
    FullInclusion,
}

/// <summary>The one placement of an IEP.</summary>
/// <param name="PeriodsPerWeek">In the general class. Only of a partial inclusion, and optional there.</param>
/// <param name="SharedActivities">The subjects or activities shared with the general class; the same.</param>
internal sealed record IepPlacement(PlacementKind Kind, int? PeriodsPerWeek, string? SharedActivities)
{
    public const int MaxPeriodsPerWeek = 100;

    /// <summary>The values as the history shows them.</summary>
    /// <param name="placement">Null while none was chosen.</param>
    public static IReadOnlyList<ServiceValue> ValuesOf(IepPlacement? placement) =>
    [
        ServiceValue.Of("placement", placement?.Kind.ToString()),
        ServiceValue.Of("periodsPerWeek", placement?.PeriodsPerWeek),
        ServiceValue.Of("sharedActivities", placement?.SharedActivities),
    ];
}
