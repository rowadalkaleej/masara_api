using Iep.Domain.Sessions;

namespace Iep.Domain.Schedules;

/// <summary>What a Supervisor gives a session in the Class Schedule.</summary>
/// <param name="Day">Null for none. Then there is no Room either.</param>
/// <param name="RoomId">Null for none.</param>
internal sealed record SessionPlan(DateOnly? Day, Guid? RoomId, SessionPriority Priority);

/// <summary>What a Draft plans for one session (glossary: Place). The session itself does not change by it in any way, so nobody else finds out. Not
/// audited, for the same reason.</summary>
internal sealed class SchedulePlace
{
    private SchedulePlace()
    {
    }

    /// <summary>The key: a session has one at most.</summary>
    public Guid SessionId { get; private set; }

    /// <summary>The branch that planned it. It counts there only, and only while the student is in it.</summary>
    public Guid BranchId { get; private set; }
    public DateOnly Day { get; private set; }
    public Guid? RoomId { get; private set; }
    public SessionPriority Priority { get; private set; }

    /// <summary>As <see cref="Session.DayOrder"/>, and in one row with those.</summary>
    public int DayOrder { get; private set; }

    /// <summary>As <see cref="Session.GroupId"/>. A group is either wholly planned by the draft or wholly in force.</summary>
    public Guid? GroupId { get; private set; }
    public Guid PlacedBy { get; private set; }
    public DateTimeOffset PlacedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    public SessionPlan Plan => new(Day, RoomId, Priority);

    /// <param name="plan">With a day.</param>
    public static SchedulePlace Of(Guid sessionId, Guid branchId, SessionPlan plan, int order, Guid by, DateTimeOffset now)
    {
        SchedulePlace place = new() { SessionId = sessionId };
        place.PutAnew(branchId, plan, order, by, now);
        return place;
    }

    /// <summary>In the place of one that no longer counts.</summary>
    /// <param name="plan">With a day.</param>
    public void PutAnew(Guid branchId, SessionPlan plan, int order, Guid by, DateTimeOffset now)
    {
        (BranchId, PlacedBy, PlacedAt) = (branchId, by, now);
        LeaveGroup();
        Put(plan, order);
    }

    /// <summary>On another day it leaves its group.</summary>
    /// <param name="plan">With a day.</param>
    public void Put(SessionPlan plan, int order)
    {
        if (plan.Day != Day)
        {
            LeaveGroup();
        }

        (Day, RoomId, Priority, DayOrder) = (plan.Day!.Value, plan.RoomId, plan.Priority, order);
    }

    public void JoinGroup(Guid groupId) => GroupId = groupId;

    public void LeaveGroup() => GroupId = null;

    public void SetDayOrder(int order) => DayOrder = order;
}
