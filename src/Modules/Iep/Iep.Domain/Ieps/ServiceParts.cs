using System.Globalization;

namespace Iep.Domain.Ieps;

/// <summary>How a service can be given, as the catalog says it. Stored by name; the names are those of the catalog.</summary>
internal enum ServiceMode
{
    Individual,
    Group,

    /// <summary>Either of the two: whoever adds the service chooses.</summary>
    Both,
}

/// <summary>One value of a service, as the history shows it; null for none.</summary>
internal sealed record ServiceValue(string Field, IepValue? Value)
{
    public static ServiceValue Of(string field, string? value) => new(field, IepValue.Of(value));

    public static ServiceValue Of(string field, int? value) => new(field, IepValue.Of(value?.ToString(CultureInfo.InvariantCulture)));

    public static ServiceValue Of(string field, DateOnly? value) => new(field, IepValue.Of(value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));

    /// <summary>What a new service brings.</summary>
    public static IReadOnlyList<IepChange> Added(IReadOnlyList<ServiceValue> values, IepValue of) =>
        [.. values.Where(v => v.Value is not null).Select(v => new IepChange(v.Field, null, v.Value, of))];

    /// <param name="before">The same fields as <paramref name="after"/>, in the same order.</param>
    public static IReadOnlyList<IepChange> Changed(IReadOnlyList<ServiceValue> before, IReadOnlyList<ServiceValue> after, IepValue? of) =>
        [.. before.Zip(after).Where(p => p.First.Value != p.Second.Value).Select(p => new IepChange(p.First.Field, p.First.Value, p.Second.Value, of))];
}
