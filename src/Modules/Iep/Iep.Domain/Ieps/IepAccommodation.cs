using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>What an accommodation changes. Stored by name; the names are those of the catalog.</summary>
internal enum AccommodationType
{
    Curriculum,
    TeachingMethod,
    ClassroomEnvironment,
    Homework,
    Tests,
    AssistiveTechnology,
}

/// <summary>What an accommodation of an IEP says.</summary>
/// <param name="Entry">The entry of the catalog.</param>
/// <param name="Subjects">None: it applies to all subjects.</param>
/// <param name="Note">Null for none.</param>
internal sealed record AccommodationTerms(PickedEntry Entry, AccommodationType Type, IReadOnlyList<PickedEntry> Subjects, string? Note);

/// <summary>An accommodation of an IEP (glossary: Accommodation). An IEP has an entry of the catalog once. One that was only suggested
/// is not part of the IEP.</summary>
internal sealed class IepAccommodation : IAuditable
{
    public const int NoteMaxLength = 500;

    private readonly List<IepAccommodationSubject> subjects = [];

    private IepAccommodation()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }

    /// <summary>Null when a Supervisor added it.</summary>
    public Guid? SuggestionId { get; private set; }
    public Guid AccommodationId { get; private set; }
    public string AccommodationCode { get; private set; } = string.Empty;
    public string AccommodationNameAr { get; private set; } = string.Empty;
    public string AccommodationNameEn { get; private set; } = string.Empty;
    public AccommodationType Type { get; private set; }

    [AuditIgnore]
    public string? Note { get; private set; }

    /// <summary>Since when it is part of the IEP. Null while its suggestion waits, and for good when that was rejected.</summary>
    public DateTimeOffset? AddedAt { get; private set; }
    public Guid? AddedBy { get; private set; }

    /// <summary>When its subjects or its note changed the last time since it was added; null when they did not.</summary>
    public DateTimeOffset? ChangedAt { get; private set; }

    /// <summary>The last time that something of it was new to its readers. Null while it is not part of the IEP.</summary>
    public DateTimeOffset? LastNewsAt => ChangedAt ?? AddedAt;

    /// <summary>None: it applies to all subjects.</summary>
    public IReadOnlyList<IepAccommodationSubject> Subjects => subjects;

    public PickedEntry Entry => new(AccommodationId, AccommodationCode, AccommodationNameAr, AccommodationNameEn);

    private AccommodationTerms Terms => new(Entry, Type, [.. subjects.Select(s => s.Subject)], Note);

    /// <summary>Not part of the IEP before <see cref="Add"/>.</summary>
    public static IepAccommodation Of(Guid iepId, AccommodationTerms terms, Guid? suggestionId)
    {
        IepAccommodation accommodation = new() { Id = Guid.CreateVersion7(), IepId = iepId, SuggestionId = suggestionId };
        accommodation.Take(terms);
        return accommodation;
    }

    /// <summary>The same accommodation on the next IEP, with its subjects and its note. Nobody has to suggest it again.</summary>
    public IepAccommodation CarryTo(Guid iepId, Guid by, DateTimeOffset now)
    {
        IepAccommodation next = Of(iepId, Terms, suggestionId: null);
        (next.AddedAt, next.AddedBy) = (now, by);
        return next;
    }

    public IReadOnlyList<IepChange> Add(Guid by, DateTimeOffset now)
    {
        (AddedAt, AddedBy) = (now, by);
        return ServiceValue.Added(ValuesOf(Terms), IepValue.Of(Entry));
    }

    /// <returns>What changed, as after each edit: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> Change(AccommodationTerms terms, DateTimeOffset now)
    {
        IReadOnlyList<IepChange> changes = ServiceValue.Changed(ValuesOf(Terms), ValuesOf(terms), IepValue.Of(Entry));
        ChangedAt = changes.Count > 0 ? now : ChangedAt;
        Take(terms);
        return changes;
    }

    /// <summary>What the IEP loses when it is taken off.</summary>
    public IReadOnlyList<IepChange> Removal() => ServiceValue.Removed(ValuesOf(Terms), IepValue.Of(Entry));

    private static ServiceValue[] ValuesOf(AccommodationTerms terms) =>
    [
        new("accommodation", IepValue.Of(terms.Entry)),
        new("subjects", IepValue.NamesOf(terms.Subjects.OrderBy(s => s.Code, StringComparer.Ordinal))),
        ServiceValue.Of("note", terms.Note),
    ];

    private void Take(AccommodationTerms terms)
    {
        (AccommodationId, AccommodationCode) = (terms.Entry.Id, terms.Entry.Code);
        (AccommodationNameAr, AccommodationNameEn, Type, Note) = (terms.Entry.NameAr, terms.Entry.NameEn, terms.Type, terms.Note);
        subjects.RemoveAll(s => terms.Subjects.All(t => t.Id != s.SubjectId));
        subjects.AddRange(terms.Subjects.Where(t => subjects.All(s => s.SubjectId != t.Id)).Select(t => IepAccommodationSubject.Of(this, t)).ToArray());
    }
}

/// <summary>A subject that an accommodation applies to.</summary>
internal sealed class IepAccommodationSubject : IAuditable
{
    private IepAccommodationSubject()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid IepAccommodationId { get; private set; }
    public Guid SubjectId { get; private set; }
    public string SubjectCode { get; private set; } = string.Empty;
    public string SubjectNameAr { get; private set; } = string.Empty;
    public string SubjectNameEn { get; private set; } = string.Empty;

    public PickedEntry Subject => new(SubjectId, SubjectCode, SubjectNameAr, SubjectNameEn);

    public static IepAccommodationSubject Of(IepAccommodation accommodation, PickedEntry subject) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = accommodation.IepId,
        IepAccommodationId = accommodation.Id,
        SubjectId = subject.Id,
        SubjectCode = subject.Code,
        SubjectNameAr = subject.NameAr,
        SubjectNameEn = subject.NameEn,
    };
}
