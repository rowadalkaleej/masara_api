using Iep.Domain.Sessions;

namespace Iep.Domain.Schedules;

/// <summary>Stored and sent by name.</summary>
internal enum ClassScheduleChangeKind
{
    /// <summary>A session came into the week.</summary>
    Placed,

    /// <summary>It got another day of the week, another Room or another priority.</summary>
    Changed,

    /// <summary>It left the week.</summary>
    Removed,

    /// <summary>The sessions of a teacher's day got another order.</summary>
    OrderChanged,

    /// <summary>It came into a group, and has the Room of that from then on.</summary>
    Grouped,

    /// <summary>It is no longer in a group, on the same day and in the same Room.</summary>
    Ungrouped,

    /// <summary>Somebody else holds it, on the same day: its service got another provider, or a substitute was set or taken off.</summary>
    TeacherChanged,
}

/// <summary>The session that changed, as it was then. It can be gone later, when its service gets fewer sessions.</summary>
internal sealed record ChangedSession(Guid SessionId, Guid StudentId, string ServiceNameAr, string ServiceNameEn, int Number);

/// <summary>Where a session stood, with the name that the Room had.</summary>
internal sealed record LoggedPlan(DateOnly? Day, string? RoomName, SessionPriority Priority);

/// <summary>A change of an approved week: who, when and what. It never changes. A session that goes from one approved week to another is one in both. The
/// student is named by id only, so that no name of theirs is kept here.</summary>
internal sealed class ClassScheduleChange
{
    private ClassScheduleChange()
    {
    }

    public Guid Id { get; private set; }
    public Guid ClassScheduleId { get; private set; }
    public ClassScheduleChangeKind Kind { get; private set; }
    public Guid ChangedBy { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }

    /// <summary>Who holds the session after it, or whose day got another order.</summary>
    public Guid TeacherId { get; private set; }

    /// <summary>Who held it before; null when it is the same person.</summary>
    public Guid? TeacherBeforeId { get; private set; }

    /// <summary>Only of another order: the day of the teacher.</summary>
    public DateOnly? OrderedDay { get; private set; }

    /// <summary>Null of another order, like all that follows.</summary>
    public Guid? SessionId { get; private set; }
    public Guid? StudentId { get; private set; }
    public string? ServiceNameAr { get; private set; }
    public string? ServiceNameEn { get; private set; }
    public int? SessionNumber { get; private set; }
    public DateOnly? DayBefore { get; private set; }
    public string? RoomBefore { get; private set; }
    public SessionPriority? PriorityBefore { get; private set; }
    public DateOnly? DayAfter { get; private set; }
    public string? RoomAfter { get; private set; }
    public SessionPriority? PriorityAfter { get; private set; }

    public static ClassScheduleChange OfSession(
        ClassSchedule schedule, ClassScheduleChangeKind kind, ChangedSession of, Guid teacherId, Guid teacherBeforeId, LoggedPlan before, LoggedPlan after,
        Guid by, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(), ClassScheduleId = schedule.Id, Kind = kind, ChangedBy = by, ChangedAt = now, TeacherId = teacherId,
            TeacherBeforeId = teacherBeforeId == teacherId ? null : teacherBeforeId,
            SessionId = of.SessionId, StudentId = of.StudentId, ServiceNameAr = of.ServiceNameAr, ServiceNameEn = of.ServiceNameEn, SessionNumber = of.Number,
            DayBefore = before.Day, RoomBefore = before.RoomName, PriorityBefore = before.Priority,
            DayAfter = after.Day, RoomAfter = after.RoomName, PriorityAfter = after.Priority,
        };

    public static ClassScheduleChange OfOrder(ClassSchedule schedule, Guid teacherId, DateOnly day, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(), ClassScheduleId = schedule.Id, Kind = ClassScheduleChangeKind.OrderChanged, ChangedBy = by, ChangedAt = now,
        TeacherId = teacherId, OrderedDay = day,
    };
}
