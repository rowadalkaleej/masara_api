using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>What a support service says.</summary>
/// <param name="Entry">The entry of the catalog's Services list.</param>
/// <param name="StartDate">Null: that of the IEP. So for <paramref name="EndDate"/>, the last day.</param>
/// <param name="ResponsibleId">Someone from the staff of the branch.</param>
/// <param name="OutsideCentre">The name of a centre that helps; null for none.</param>
internal sealed record SupportServiceTerms(
    PickedEntry Entry, string Goal, string Activities, DateOnly? StartDate, DateOnly? EndDate, Guid ResponsibleId, string? OutsideCentre);

/// <summary>A support service of an IEP (glossary: Support service). It has no sessions, and naming someone in it gives them no
/// access. One that was only suggested is not part of the IEP. One that stops gets an end date. It is removed
/// from a Draft only.</summary>
internal sealed class SupportService : IAuditable
{
    public const int CentreMaxLength = 200;

    private SupportService()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }

    /// <summary>Null when a Supervisor added it.</summary>
    public Guid? SuggestionId { get; private set; }
    public Guid ServiceId { get; private set; }
    public string ServiceCode { get; private set; } = string.Empty;
    public string ServiceNameAr { get; private set; } = string.Empty;
    public string ServiceNameEn { get; private set; } = string.Empty;

    [AuditIgnore]
    public string Goal { get; private set; } = string.Empty;

    [AuditIgnore]
    public string Activities { get; private set; } = string.Empty;
    public DateOnly? StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public Guid ResponsibleId { get; private set; }

    [AuditIgnore]
    public string? OutsideCentre { get; private set; }

    /// <summary>Since when it is part of the IEP. Null while its suggestion waits, and for good when that was rejected.</summary>
    public DateTimeOffset? AddedAt { get; private set; }
    public Guid? AddedBy { get; private set; }

    public PickedEntry Entry => new(ServiceId, ServiceCode, ServiceNameAr, ServiceNameEn);

    /// <summary>Its end date has come.</summary>
    /// <param name="today">In the branch of the student.</param>
    public bool HasEnded(DateOnly today) => EndDate <= today;

    private SupportServiceTerms Terms => new(Entry, Goal, Activities, StartDate, EndDate, ResponsibleId, OutsideCentre);

    /// <summary>Not part of the IEP before <see cref="Add"/>.</summary>
    public static SupportService Of(Guid iepId, SupportServiceTerms terms, Guid? suggestionId)
    {
        SupportService service = new() { Id = Guid.CreateVersion7(), IepId = iepId, SuggestionId = suggestionId };
        service.Take(terms);
        return service;
    }

    /// <summary>The same service on the next IEP, where nobody has to suggest it again.</summary>
    public SupportService CarryTo(Guid iepId, Guid by, DateTimeOffset now)
    {
        SupportService next = Of(iepId, Terms, suggestionId: null);
        (next.AddedAt, next.AddedBy) = (now, by);
        return next;
    }

    /// <param name="responsible">Who is responsible, as the history shows them.</param>
    public IReadOnlyList<IepChange> Add(IepValue responsible, Guid by, DateTimeOffset now)
    {
        (AddedAt, AddedBy) = (now, by);
        return ServiceValue.Added(ValuesOf(Terms, responsible), IepValue.Of(Entry));
    }

    /// <summary>What goes with it when it is taken off the IEP.</summary>
    public IReadOnlyList<IepChange> Removal(IepValue responsible) => ServiceValue.Removed(ValuesOf(Terms, responsible), IepValue.Of(Entry));

    /// <param name="before">Who is responsible until now, as the history shows them.</param>
    /// <param name="after">Who is from now on.</param>
    /// <returns>What changed, as after each edit: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> Change(SupportServiceTerms terms, IepValue before, IepValue after)
    {
        IReadOnlyList<IepChange> changes = ServiceValue.Changed(ValuesOf(Terms, before), ValuesOf(terms, after), IepValue.Of(Entry));
        Take(terms);
        return changes;
    }

    /// <param name="on">Its last day.</param>
    public IReadOnlyList<IepChange> End(DateOnly on)
    {
        IReadOnlyList<IepChange> changes =
            ServiceValue.Changed([ServiceValue.Of("endDate", EndDate)], [ServiceValue.Of("endDate", on)], IepValue.Of(Entry));
        EndDate = on;
        return changes;
    }

    private static ServiceValue[] ValuesOf(SupportServiceTerms terms, IepValue responsible) =>
    [
        new("service", IepValue.Of(terms.Entry)),
        ServiceValue.Of("goal", terms.Goal),
        ServiceValue.Of("activities", terms.Activities),
        ServiceValue.Of("startDate", terms.StartDate),
        ServiceValue.Of("endDate", terms.EndDate),
        new("responsible", responsible),
        ServiceValue.Of("outsideCentre", terms.OutsideCentre),
    ];

    private void Take(SupportServiceTerms terms)
    {
        (ServiceId, ServiceCode, ServiceNameAr, ServiceNameEn) = (terms.Entry.Id, terms.Entry.Code, terms.Entry.NameAr, terms.Entry.NameEn);
        (Goal, Activities, StartDate, EndDate) = (terms.Goal, terms.Activities, terms.StartDate, terms.EndDate);
        (ResponsibleId, OutsideCentre) = (terms.ResponsibleId, terms.OutsideCentre);
    }
}
