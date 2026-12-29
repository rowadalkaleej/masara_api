using Iep.Domain.Ieps;

namespace Iep.Domain.Sessions;

/// <summary>What becomes of the sessions of one service when it is brought to its total. Nothing changes before <see cref="Apply"/>.</summary>
internal sealed class SessionSet
{
    private readonly IReadOnlyCollection<Session> sessions;
    private readonly int missing;
    private readonly DateOnly today;

    /// <param name="sessions">Every one that the service has.</param>
    /// <param name="total">How many it should have.</param>
    /// <param name="placed">Those that have a place in the draft of a Class Schedule, by id.</param>
    /// <param name="today">In the branch. A service that has ended by then gets no new ones.</param>
    /// <param name="keepsDays">Only those without a day can go, so more can stay than the total says.</param>
    public SessionSet(
        SessionService service, IReadOnlyCollection<Session> sessions, int total, IReadOnlySet<Guid> placed, DateOnly today, bool keepsDays)
    {
        (Service, this.sessions, this.today) = (service, sessions, today);
        missing = !service.HasEnded(today) ? Math.Max(total - sessions.Count, 0) : 0;
        Removed =
        [
            .. sessions.Where(s => !IsFixed(s) && !(keepsDays && s.PlannedDate is not null)).OrderBy(s => s.PlannedDate is not null).ThenByDescending(s => s.PlannedDate)
                .ThenBy(s => placed.Contains(s.Id)).ThenByDescending(s => s.Number)
                .Take(Math.Max(sessions.Count - total, 0)),
        ];
    }

    public SessionService Service { get; }

    /// <summary>Only Planned ones that need not stay: first those without a day, from the last number down and those with a place last, then those with a
    /// day, from the latest one down.</summary>
    public IReadOnlyList<Session> Removed { get; }

    public int CountBefore => sessions.Count;

    public int CountAfter => sessions.Count - Removed.Count + missing;

    /// <summary>Those that are never removed: the ones that are no longer Planned, also when they were Not held, and those that
    /// <see cref="Session.StaysForItsGroup"/>.</summary>
    public int Fixed => sessions.Count(IsFixed);

    /// <summary>The Planned ones that stay and go to another provider.</summary>
    public int Moved => Staying.Count(s => s.GoesTo(Service, today));

    private bool IsFixed(Session session) => !session.IsPlanned || session.StaysForItsGroup(today);

    private IEnumerable<Session> Staying => sessions.Except(Removed).Where(s => s.IsPlanned).OrderBy(s => s.Number);

    /// <summary>The Planned ones that stay take what the service says now, and close the gaps in their order. The others keep their number, and a
    /// Planned one passes over it.</summary>
    /// <returns>The new ones.</returns>
    public IReadOnlyList<Session> Apply()
    {
        var kept = sessions.Where(s => !s.IsPlanned).Select(s => s.Number).ToHashSet();
        using IEnumerator<int> free = Enumerable.Range(1, int.MaxValue).Where(n => !kept.Contains(n)).GetEnumerator();
        foreach (Session staying in Staying.ToArray())
        {
            free.MoveNext();
            staying.Follow(Service, free.Current, today);
        }

        List<Session> added = [];
        while (added.Count < missing)
        {
            free.MoveNext();
            added.Add(Session.Of(Service, free.Current));
        }

        return added;
    }
}
