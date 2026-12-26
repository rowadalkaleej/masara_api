using System.Text.Json;

namespace Iep.Domain.Ieps;

/// <summary>What was done. Stored by name.</summary>
internal enum IepHistoryKind
{
    /// <summary>The system made the Draft when a Supervisor approved the diagnosis.</summary>
    Created,
}

/// <summary>One value that changed; null for none.</summary>
/// <param name="Field">A name that the screens translate.</param>
internal sealed record IepChange(string Field, IepValue? Before, IepValue? After);

/// <summary>A text in both languages, or a <paramref name="Value"/> that is the same in both: a number, a date or a value of a
/// list.</summary>
internal sealed record IepValue(string? Value, string? Ar, string? En)
{
    public static IepValue Of(PickedEntry entry) => new(null, entry.NameAr, entry.NameEn);
}

/// <summary>A line of the history of an IEP, for its readers. It never changes. The audit log stands beside it.</summary>
internal sealed class IepHistoryEntry
{
    private IepHistoryEntry()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public IepHistoryKind Kind { get; private set; }

    /// <summary>The person who really acted.</summary>
    public Guid DoneBy { get; private set; }
    public DateTimeOffset DoneAt { get; private set; }

    /// <summary>JSON array of <see cref="IepChange"/>.</summary>
    public string Changes { get; private set; } = "[]";

    public static IepHistoryEntry Of(Guid iepId, IepHistoryKind kind, IReadOnlyList<IepChange> changes, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        Kind = kind,
        DoneBy = by,
        DoneAt = now,
        Changes = JsonSerializer.Serialize(changes, JsonSerializerOptions.Web),
    };

    public IReadOnlyList<IepChange> ReadChanges() => JsonSerializer.Deserialize<IepChange[]>(Changes, JsonSerializerOptions.Web)!;
}
