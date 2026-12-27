using Iep.Domain.Sessions;

namespace Iep.Domain.Schedules;

/// <summary>A session in the list of a teacher's day.</summary>
/// <param name="Order">Null for one that never got a number. It stands last.</param>
/// <param name="IsLocked">It keeps its number: it is started, held or Not held.</param>
internal sealed record DayEntry(Guid SessionId, SessionPriority Priority, int? Order, bool IsLocked);

/// <summary>The one rule for the order of a teacher's day: High, Normal, Low, and in each of these by the number that somebody gave. A new one goes last.
/// The numbers can have gaps, and those that are shown are counted anew.</summary>
internal static class DayList
{
    public static IReadOnlyList<DayEntry> InOrder(IEnumerable<DayEntry> entries) =>
        [.. entries.OrderBy(e => e.Priority).ThenBy(e => e.Order ?? int.MaxValue).ThenBy(e => e.SessionId)];

    /// <summary>The number that puts a session at the end of its priority.</summary>
    /// <param name="entries">Those of the day, whatever their priority.</param>
    public static int NextOrder(IEnumerable<DayEntry> entries) => entries.Max(e => e.Order).GetValueOrDefault() + 1;

    /// <summary>The numbers that give this order. The priorities stay groups, whatever is asked, and a locked session stays where it is: the others take
    /// the numbers around it.</summary>
    /// <param name="asked">Every session of the day, once.</param>
    /// <returns>Only what changes, by session.</returns>
    public static IReadOnlyDictionary<Guid, int> Reorder(IReadOnlyCollection<DayEntry> entries, IReadOnlyList<Guid> asked)
    {
        var place = asked.Select((id, at) => (id, at)).ToDictionary(a => a.id, a => a.at);
        Dictionary<Guid, int> changed = [];
        foreach (IGrouping<SessionPriority, DayEntry> group in InOrder(entries).GroupBy(e => e.Priority))
        {
            // Two have the same number when one of them came with another provider. Then the second gets the next one.
            List<int> free = [];
            int last = 0;
            foreach (DayEntry entry in group)
            {
                last = entry.IsLocked ? Math.Max(entry.Order ?? 0, last) : Math.Max(entry.Order ?? 0, last + 1);
                if (!entry.IsLocked)
                {
                    free.Add(last);
                }
            }

            foreach ((DayEntry entry, int order) in group.Where(e => !e.IsLocked).OrderBy(e => place[e.SessionId]).Zip(free))
            {
                if (entry.Order != order)
                {
                    changed.Add(entry.SessionId, order);
                }
            }
        }

        return changed;
    }
}
