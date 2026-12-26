using System.Text.Json;

namespace Iep.Domain.Ieps;

/// <summary>What was done. Stored by name.</summary>
internal enum IepHistoryKind
{
    /// <summary>The system made the Draft when a Supervisor approved the diagnosis.</summary>
    Created,
    AgeRangeChosen,

    /// <summary>With the settings that the new template changed.</summary>
    TemplateSwitched,

    /// <summary>A Supervisor pressed start on the first screen.</summary>
    SetUp,
    SettingsChanged,
    PresentLevelChanged,
    FamilyPrioritiesChanged,
    StudentViewsChanged,
    SessionServiceAdded,
    SessionServiceChanged,
    SessionServiceEnded,

    /// <summary>With the objectives that somebody took over at the same time.</summary>
    ServiceProviderChanged,

    /// <summary>Objectives got another responsible person, after the provider was changed.</summary>
    ObjectivesHandedOver,

    /// <summary>A Supervisor added it, or approved the suggestion.</summary>
    SupportServiceAdded,
    SupportServiceChanged,
    SupportServiceEnded,
    StaffMedicalNoteChanged,

    /// <summary>Says only that they changed: not every reader of the history may read them.</summary>
    MedicationsChanged,
}

/// <summary>One value that changed; null for none.</summary>
/// <param name="Field">A name that the screens translate.</param>
/// <param name="Of">What the field belongs to when an IEP has it more than once: a domain, a service, an objective.</param>
internal sealed record IepChange(string Field, IepValue? Before, IepValue? After, IepValue? Of = null);

/// <summary>A text in both languages, or a <paramref name="Value"/> that is the same in both: a number, a date or a value of a
/// list.</summary>
internal sealed record IepValue(string? Value, string? Ar, string? En)
{
    public static IepValue Of(PickedEntry entry) => new(null, entry.NameAr, entry.NameEn);

    public static IepValue? Of(string? value) => value is null ? null : new IepValue(value, null, null);

    public static IepValue? Of(BilingualText text) => text is { Ar: null, En: null } ? null : new IepValue(null, text.Ar, text.En);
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
