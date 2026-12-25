using System.Reflection;
using BuildingBlocks.Events;

namespace Architecture.Tests;

/// <summary>
/// An integration event is kept as JSON on the outbox and read by other modules, so it carries flat values only: ids,
/// numbers, texts, times, enums and lists of those. A nested record would tie every reader to its shape.
/// </summary>
public class IntegrationEventTests
{
    /// <summary>Events that carry more, as "Type.Property". A new one is made flat instead of being added here.</summary>
    private static readonly string[] Exceptions = [];

    private static readonly Type[] FlatTypes =
        [typeof(string), typeof(decimal), typeof(Guid), typeof(DateTimeOffset), typeof(DateTime), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan)];

    [Fact]
    public void EveryIntegrationEvent_CarriesFlatValuesOnly()
    {
        Type[] events = [.. ModuleAssemblies.WithSuffix(".Contracts").SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IIntegrationEvent)))];

        Assert.NotEmpty(events);
        Assert.Equal(Exceptions, events.SelectMany(NotFlat).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ANestedValue_IsFound_AloneOrInAList() =>
        Assert.Equal([$"{nameof(Sample)}.{nameof(Sample.Nested)}", $"{nameof(Sample)}.{nameof(Sample.NestedList)}"], NotFlat(typeof(Sample)));

    private static IEnumerable<string> NotFlat(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => !IsFlat(p.PropertyType) && !IsListOfFlat(p.PropertyType)).Select(p => $"{type.Name}.{p.Name}");

    private static bool IsFlat(Type type)
    {
        Type value = Nullable.GetUnderlyingType(type) ?? type;
        return value.IsPrimitive || value.IsEnum || FlatTypes.Contains(value);
    }

    private static bool IsListOfFlat(Type type) => type.IsArray
        ? IsFlat(type.GetElementType()!)
        : type.IsGenericType && type.GetGenericArguments() is [Type item] && type.IsAssignableTo(typeof(IEnumerable<>).MakeGenericType(item)) && IsFlat(item);

    private sealed record Sample(
        Guid EventId, DateTimeOffset OccurredAtUtc, string? Text, decimal? Number, DayOfWeek Day, IReadOnlyList<Guid> Ids, string[] Texts,
        Inner Nested, IReadOnlyList<Inner> NestedList) : IIntegrationEvent;

    private sealed record Inner(string Text);
}
