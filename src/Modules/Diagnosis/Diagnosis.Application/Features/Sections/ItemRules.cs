namespace Diagnosis.Application.Features.Sections;

/// <summary>What the forms that say something about items have in common.</summary>
internal static class ItemRules
{
    /// <summary>No item is there twice. A missing list or id has an error of its own.</summary>
    public static bool OncePerItem(IEnumerable<Guid?>? itemIds)
    {
        Guid[] items = [.. (itemIds ?? []).OfType<Guid>()];
        return items.Distinct().Count() == items.Length;
    }
}
