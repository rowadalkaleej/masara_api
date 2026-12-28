using Iep.Domain.Schedules;
using Iep.Domain.Sessions;

namespace Iep.Application.Features.Schedules;

/// <summary>Plans a whole empty week at once. It asks no database and saves nothing: the answer is the week with its places. Each session is checked with those
/// that were placed before it, and what cannot stand there stays to place.</summary>
internal static class WeekPlanner
{
    /// <summary>Everything that stands in the week before is repeated on the same day of the week, with the next sessions of its service. Of a service no more
    /// is taken than it has left, the earliest first. One that is refused, or falls outside the dates of its service, is not replaced by a later one.</summary>
    public static PlannedWeek Copy(PlannedWeek week)
    {
        // By the day, whoever holds them: the provider of a session that a substitute held gets it among their own.
        var orders = week.Previous.GroupBy(s => s.Day)
            .SelectMany(d => DayList.InOrder(d.Select(s => s.Entry)).Select((e, at) => (e.SessionId, Order: at + 1))).ToDictionary(e => e.SessionId, e => e.Order);
        IEnumerable<ScheduledSession> repeated = week.Previous.Where(s => week.Services.ContainsKey(s.Service.Id)).GroupBy(s => s.Service.Id)
            .SelectMany(s => s.OrderBy(p => p.Day).ThenBy(p => orders[p.Session.Id]).Take(week.LeftOf(week.Services[s.Key])));

        // A group is placed at once, so that nothing else takes its minutes in between.
        ScheduledSession[][] together =
        [
            .. repeated.OrderBy(s => s.Day).ThenBy(s => orders[s.Session.Id]).GroupBy(s => s.GroupId ?? s.Session.Id).Select(g => g.ToArray()),
        ];
        foreach (ScheduledSession[] sessions in together)
        {
            List<Guid> placed = [];
            foreach (ScheduledSession old in sessions.Where(s => s.Service.RunsOn(s.Day.AddDays(7))))
            {
                ServiceToPlan of = week.Services[old.Service.Id];
                Session next = of.Next!;
                ScheduledSession coming = week.Placed(of, next, old.Plan with { Day = old.Day.AddDays(7) }, orders[old.Session.Id]);
                week = Join(week, coming, placed.Select(id => week.Find(id)!)) ?? Place(week, coming);
                if (week.Find(next.Id) is not null)
                {
                    placed.Add(next.Id);
                }
            }
        }

        return week;
    }

    /// <summary>Everything that is left goes to its suggested day. What has the fewest days to choose from goes first, and then the longest. The rest of the
    /// order only sees to it that the same week is always filled in the same way.</summary>
    public static PlannedWeek Fill(PlannedWeek week)
    {
        (ServiceToPlan Of, Session Session)[] left =
        [
            .. week.Services.Values.SelectMany(s => s.Upcoming.Take(week.LeftOf(s)).Select(u => (Of: s, Session: u)))
                .OrderBy(s => week.Week.Days.Count(d => s.Of.Service.RunsOn(d.Date) && week.Planning.RefusalOfDay(s.Of.ToPlan(s.Session), d.Date) is null))
                .ThenByDescending(s => s.Session.Minutes).ThenBy(s => s.Of.Iep.StudentId).ThenBy(s => s.Of.Service.Id).ThenBy(s => s.Session.Number),
        ];
        foreach (Guid serviceId in left.Select(s => s.Of.Service.Id))
        {
            // Always the next one, as by hand: while it finds no day, none after it is placed.
            ServiceToPlan of = week.Services[serviceId];
            Session session = of.Next!;
            if (week.SuggestedDay(of, session) is { } day)
            {
                week = week.With(week.Placed(of, session, new SessionPlan(day, null, SessionPriority.Normal), week.NextOrder(session.HolderId, day)));
            }
        }

        return week;
    }

    /// <summary>The week with the session by itself, without its Room when only that is in the way. The same week when the day refuses it.</summary>
    private static PlannedWeek Place(PlannedWeek week, ScheduledSession coming)
    {
        SessionToPlan wanted = coming.ToPlan(coming.Day);
        return week.Planning.RefusalOfDay(wanted, coming.Day) is not null ? week
            : week.With(week.Planning.RefusalOf(wanted, coming.Day, coming.Plan.RoomId) is null ? coming : InRoom(coming, null));
    }

    /// <summary>The week with the session in one group with those that came before it from the same one; null when it cannot be with them. When it does not fit
    /// into their Room, none of them has one.</summary>
    /// <param name="before">On the same day.</param>
    private static PlannedWeek? Join(PlannedWeek week, ScheduledSession coming, IEnumerable<ScheduledSession> before)
    {
        if (before.FirstOrDefault(s => s.Session.HolderId == coming.Session.HolderId && s.Service.IsGroup) is not { } to)
        {
            return null;
        }

        ScheduledSession[] members = [to, .. week.TogetherWith(to)];
        if (week.Planning.RefusalOfDay(coming.ToPlan(coming.Day) with { Together = [.. members.Select(m => m.Session.Id)] }, coming.Day) is not null)
        {
            return null;
        }

        foreach (Guid? room in new[] { to.Plan.RoomId, null })
        {
            if (week.RefusalOfJoining(coming, InRoom(to, room)) is null)
            {
                Guid group = to.GroupId ?? Guid.CreateVersion7();
                ScheduledSession[] all = [.. members, coming];
                return week.With(
                    [.. all.Select(s => InRoom(s, room) with { GroupId = group, Together = [.. all.Select(o => o.Session.Id).Where(id => id != s.Session.Id)] })]);
            }
        }

        return null;
    }

    /// <summary>The place is a new one, because the week that has the old one stays as it is.</summary>
    private static ScheduledSession InRoom(ScheduledSession session, Guid? roomId)
    {
        SchedulePlace place = session.Place!;
        return session with
        {
            Place = SchedulePlace.Of(place.SessionId, place.BranchId, place.Plan with { RoomId = roomId }, place.DayOrder, place.PlacedBy, place.PlacedAt),
        };
    }
}
