namespace BuildingBlocks;

public static class LookupExtensions
{
    /// <summary>What belongs to the id; null for no id, such as when nobody did something, and for one that is not among them.</summary>
    public static TValue? Of<TValue>(this IReadOnlyDictionary<Guid, TValue> values, Guid? id)
        where TValue : class =>
        id is { } key ? values.GetValueOrDefault(key) : null;
}
