using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>What a Supervisor sets on a session service.</summary>
/// <param name="Entry">The entry of the catalog's Services list.</param>
/// <param name="EntryMode">What the entry said about individual or group when it was picked.</param>
/// <param name="StartDate">Null: that of the IEP. So for <paramref name="EndDate"/>, the last day.</param>
internal sealed record SessionServiceTerms(
    PickedEntry Entry, ServiceMode EntryMode, int SessionsPerWeek, int SessionMinutes, bool IsGroup, DateOnly? StartDate, DateOnly? EndDate);

/// <summary>A session service of an IEP (glossary: Session service). An IEP can have the same entry of the catalog several times,
/// each with a provider of its own. One that stops gets an end date. It is removed from a Draft only.</summary>
internal sealed class SessionService : IAuditable
{
    /// <summary>A sanity limit, for a total by hand and a calculated one: the most sessions per week for nearly four years. Nothing limits the end
    /// date of an IEP.</summary>
    public const int MaxTotal = 10_000;

    private SessionService()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid ServiceId { get; private set; }
    public string ServiceCode { get; private set; } = string.Empty;
    public string ServiceNameAr { get; private set; } = string.Empty;
    public string ServiceNameEn { get; private set; } = string.Empty;
    public ServiceMode EntryMode { get; private set; }

    /// <summary>The user who gives it. On the care team when they were chosen.</summary>
    public Guid ProviderId { get; private set; }
    public int SessionsPerWeek { get; private set; }
    public int SessionMinutes { get; private set; }
    public bool IsGroup { get; private set; }
    public DateOnly? StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }

    /// <summary>The number of sessions that a Supervisor set; null while it is calculated.</summary>
    public int? TotalByHand { get; private set; }

    /// <summary>The extra sessions beside a calculated total. None beside one by hand, which grows itself.</summary>
    public int ExtraSessions { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }
    public Guid AddedBy { get; private set; }

    public PickedEntry Entry => new(ServiceId, ServiceCode, ServiceNameAr, ServiceNameEn);

    /// <summary>Its end date has come.</summary>
    /// <param name="today">In the branch of the student.</param>
    public bool HasEnded(DateOnly today) => EndDate <= today;

    /// <summary>The day is not outside the dates of its own. An empty one is that of the IEP, which the checks of a day know.</summary>
    public bool RunsOn(DateOnly day) => !(day < StartDate) && !(day > EndDate);

    /// <summary>What a Supervisor set, else sessions per week times weeks, from the first day to the last, and the extra ones. A part of a week
    /// counts as a whole one. An empty date is that of the IEP, and only the days within the IEP count. Null until both days are known.</summary>
    /// <param name="iepStart">Null on a Draft, like <paramref name="iepEnd"/>.</param>
    public int? TotalIn(DateOnly? iepStart, DateOnly? iepEnd)
    {
        DateOnly? first = StartDate is null || iepStart > StartDate ? iepStart : StartDate;
        DateOnly? last = EndDate is null || iepEnd < EndDate ? iepEnd : EndDate;
        return TotalByHand
            ?? (first is not { } start || last is not { } end ? null
                : Math.Min(MaxTotal, ExtraSessions + (end < start ? 0 : SessionsPerWeek * ((end.DayNumber - start.DayNumber) / 7 + 1))));
    }

    private ServiceValue[] Values =>
    [
        new("service", IepValue.Of(Entry)),
        ServiceValue.Of("sessionsPerWeek", SessionsPerWeek),
        ServiceValue.Of("sessionMinutes", SessionMinutes),
        ServiceValue.Of("mode", (IsGroup ? ServiceMode.Group : ServiceMode.Individual).ToString()),
        ServiceValue.Of("startDate", StartDate),
        ServiceValue.Of("endDate", EndDate),
        ServiceValue.Of("totalByHand", TotalByHand),
        ServiceValue.Of("extraSessions", ExtraSessions == 0 ? null : ExtraSessions),
    ];

    /// <param name="provider">Who gives it, as the history shows them.</param>
    public static (SessionService Service, IReadOnlyList<IepChange> Changes) Add(
        Guid iepId, SessionServiceTerms terms, Guid providerId, IepValue provider, Guid by, DateTimeOffset now)
    {
        SessionService service = new() { Id = Guid.CreateVersion7(), IepId = iepId, ProviderId = providerId, AddedAt = now, AddedBy = by };
        service.Take(terms);
        return (service, ServiceValue.Added(service.ValuesWith(provider), service.Named(provider)));
    }

    /// <summary>What goes with it when it is taken off the IEP, a total by hand included.</summary>
    public IReadOnlyList<IepChange> Removal(IepValue provider) => ServiceValue.Removed(ValuesWith(provider), Named(provider));

    /// <summary>The same service on the next IEP, with the dates and the total that somebody set. The extra sessions stay behind.</summary>
    public SessionService CarryTo(Guid iepId, Guid by, DateTimeOffset now)
    {
        SessionService next = new()
        {
            Id = Guid.CreateVersion7(), IepId = iepId, ProviderId = ProviderId, TotalByHand = TotalByHand, AddedAt = now, AddedBy = by,
        };
        next.Take(new SessionServiceTerms(Entry, EntryMode, SessionsPerWeek, SessionMinutes, IsGroup, StartDate, EndDate));
        return next;
    }

    /// <returns>What changed, as after each edit: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> Change(SessionServiceTerms terms, IepValue provider)
    {
        ServiceValue[] before = Values;
        IepValue of = Named(provider);
        Take(terms);
        return ServiceValue.Changed(before, Values, of);
    }

    /// <summary>The extra sessions are no longer counted apart.</summary>
    /// <param name="total">Null for the calculated one.</param>
    public IReadOnlyList<IepChange> SetTotal(int? total, IepValue provider)
    {
        ServiceValue[] before = Values;
        (TotalByHand, ExtraSessions) = (total, 0);
        return ServiceValue.Changed(before, Values, Named(provider));
    }

    /// <param name="more">1, or more when the recorded sessions are more than a calculated total: the total then catches up with them.</param>
    public IReadOnlyList<IepChange> AddExtra(int more, IepValue provider)
    {
        ServiceValue[] before = Values;
        if (TotalByHand is { } byHand)
        {
            TotalByHand = byHand + more;
        }
        else
        {
            ExtraSessions += more;
        }

        return ServiceValue.Changed(before, Values, Named(provider));
    }

    /// <param name="on">Its last day.</param>
    public IReadOnlyList<IepChange> End(DateOnly on, IepValue provider)
    {
        ServiceValue[] before = Values;
        EndDate = on;
        return ServiceValue.Changed(before, Values, Named(provider));
    }

    public IepChange GiveTo(Guid providerId, IepValue before, IepValue after)
    {
        ProviderId = providerId;
        return new IepChange("provider", before, after, IepValue.Of(Entry));
    }

    private ServiceValue[] ValuesWith(IepValue provider) => [.. Values, new ServiceValue("provider", provider)];

    /// <summary>With its provider: an IEP can have the same entry twice.</summary>
    public IepValue Named(IepValue provider) => new(null, $"{ServiceNameAr} ({provider.Ar})", $"{ServiceNameEn} ({provider.En})");

    private void Take(SessionServiceTerms terms)
    {
        (ServiceId, ServiceCode, ServiceNameAr, ServiceNameEn) = (terms.Entry.Id, terms.Entry.Code, terms.Entry.NameAr, terms.Entry.NameEn);
        (EntryMode, SessionsPerWeek, SessionMinutes, IsGroup) = (terms.EntryMode, terms.SessionsPerWeek, terms.SessionMinutes, terms.IsGroup);
        (StartDate, EndDate) = (terms.StartDate, terms.EndDate);
    }
}
