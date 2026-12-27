using Iep.Domain.Ieps;

namespace Iep.Domain.Sessions;

/// <summary>Stored and sent by name.</summary>
internal enum SessionStatus
{
    /// <summary>It is to be held. Only such a one is moved, renumbered or removed.</summary>
    Planned,

    /// <summary>Somebody records it and has not signed it.</summary>
    Draft,

    /// <summary>Signed, and something that it needs is missing.</summary>
    Incomplete,
    Complete,
    NotHeld,
}

/// <summary>How important it is to hold it. Stored and sent by name.</summary>
internal enum SessionPriority
{
    High,
    Normal,
    Low,
}

/// <summary>A Session of a session service (glossary: Session). It names the service, and the service names the IEP. It has a day at most, and never a
/// clock time. Not audited: an IEP can have thousands, and its history has a line for each act.</summary>
internal sealed class Session
{
    private Session()
    {
    }

    public Guid Id { get; private set; }
    public Guid SessionServiceId { get; private set; }

    /// <summary>Its place in the service, from 1: the 3 of "Session 3 of 24".</summary>
    public int Number { get; private set; }

    /// <summary>The user who gives it.</summary>
    public Guid ProviderId { get; private set; }

    /// <summary>How long it is planned to be.</summary>
    public int Minutes { get; private set; }
    public SessionStatus Status { get; private set; }

    /// <summary>Null while it has no day.</summary>
    public DateOnly? PlannedDate { get; private set; }

    /// <summary>A Room of the branch; null for none.</summary>
    public Guid? RoomId { get; private set; }
    public SessionPriority Priority { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>, of the session alone: the version of the IEP does not move with it.</summary>
    public uint Version { get; private set; }

    public bool IsPlanned => Status == SessionStatus.Planned;

    public static Session Of(SessionService service, int number) =>
        new()
        {
            Id = Guid.CreateVersion7(), SessionServiceId = service.Id, Number = number, ProviderId = service.ProviderId, Minutes = service.SessionMinutes,
            Status = SessionStatus.Planned, Priority = SessionPriority.Normal,
        };

    /// <summary>Whether it goes to the provider that the service has now. One whose day has passed stays: who had it can have held it.</summary>
    /// <param name="today">In the branch.</param>
    public bool GoesTo(SessionService service, DateOnly today) => ProviderId != service.ProviderId && !(PlannedDate < today);

    /// <summary>Takes what the service says now.</summary>
    /// <param name="today">In the branch.</param>
    public void Follow(SessionService service, int number, DateOnly today)
    {
        ProviderId = GoesTo(service, today) ? service.ProviderId : ProviderId;
        (Number, Minutes) = (number, service.SessionMinutes);
    }

    /// <summary>It is no longer in the past, so the provider that the service has now gives it.</summary>
    /// <param name="day">Today or later; null for none.</param>
    public void PlanFor(DateOnly? day, SessionService service) => (PlannedDate, ProviderId) = (day, service.ProviderId);
}
