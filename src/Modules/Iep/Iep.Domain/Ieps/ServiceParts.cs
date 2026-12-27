namespace Iep.Domain.Ieps;

/// <summary>How a service can be given, as the catalog says it. Stored by name; the names are those of the catalog.</summary>
internal enum ServiceMode
{
    Individual,
    Group,

    /// <summary>Either of the two: whoever adds the service chooses.</summary>
    Both,
}

/// <summary>One value of a service, or of another part of an IEP, as the history shows it; null for none.</summary>
internal sealed record ServiceValue(string Field, IepValue? Value)
{
    public static ServiceValue Of(string field, string? value) => new(field, IepValue.Of(value));

    public static ServiceValue Of(string field, int? value) => new(field, IepValue.Of(value));

    public static ServiceValue Of(string field, DateOnly? value) => new(field, IepValue.Of(value));

    /// <summary>What a new part brings.</summary>
    /// <param name="values">Its name comes first. That is left out, because each of the others has it as its subject. When there is no other,
    /// the name is the one line, without a subject.</param>
    public static IReadOnlyList<IepChange> Added(IReadOnlyList<ServiceValue> values, IepValue of)
    {
        IepChange[] others = [.. values.Skip(1).Where(v => v.Value is not null).Select(v => new IepChange(v.Field, null, v.Value, of))];
        return others.Length > 0 ? others : [new IepChange(values[0].Field, null, values[0].Value)];
    }

    /// <summary>What goes with a part that is taken out, by the same rule.</summary>
    public static IReadOnlyList<IepChange> Removed(IReadOnlyList<ServiceValue> values, IepValue of) =>
        [.. Added(values, of).Select(c => c with { Before = c.After, After = null })];

    /// <param name="before">The same fields as <paramref name="after"/>, in the same order.</param>
    public static IReadOnlyList<IepChange> Changed(IReadOnlyList<ServiceValue> before, IReadOnlyList<ServiceValue> after, IepValue? of) =>
        [.. before.Zip(after).Where(p => p.First.Value != p.Second.Value).Select(p => new IepChange(p.First.Field, p.First.Value, p.Second.Value, of))];
}
