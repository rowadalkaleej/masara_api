using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>In which way an IEP ended. Stored and sent by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum IepEndKind
{
    /// <summary>Its grace period ran out: Completed by the system.</summary>
    ByItself,

    /// <summary>A Supervisor completed it.</summary>
    ByHand,

    /// <summary>A Supervisor cancelled it, with a reason.</summary>
    Cancelled,

    /// <summary>Completed because a Supervisor activated the next one.</summary>
    NextActivated,
}

/// <summary>Why the system, and no person, rejected something. Stored and sent by name, for the screens to put into words. The audit
/// log shows the numbers, so a new one goes last.</summary>
internal enum SystemRejection
{
    IepEnded,
}

/// <summary>Where an Active IEP stands around its end date. The names are sent.</summary>
internal enum EndPeriod
{
    /// <summary>The days before the end date, the end date included.</summary>
    Notice,

    /// <summary>The days after the end date, until the IEP is Completed.</summary>
    Grace,
}

/// <summary>The end of an IEP: what comes before it, and in which way it came.</summary>
internal sealed partial class IndividualPlan
{
    /// <summary>Null while it is open, like the moment.</summary>
    public IepEndKind? EndedHow { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Null when it ended by itself, too.</summary>
    public Guid? EndedBy { get; private set; }

    /// <summary>Only of a cancelled one.</summary>
    [AuditIgnore]
    public string? CancelReason { get; private set; }

    /// <summary>The last time that it was made Active again after an end; null when it never was.</summary>
    public DateTimeOffset? ReopenedAt { get; private set; }

    /// <summary>Null on an IEP that is not Active, and before its notice period.</summary>
    /// <param name="today">In the branch of the student.</param>
    public EndPeriod? PeriodOn(DateOnly today) =>
        Status != IepStatus.Active || DaysLeft(today) is not { } left || left > NoticeDays ? null : left >= 0 ? EndPeriod.Notice : EndPeriod.Grace;

    /// <summary>The last day of the grace period is past, so it is Completed by itself.</summary>
    public bool IsOver(DateOnly today) => Status == IepStatus.Active && IsOverWith(GraceDays, today);

    /// <summary>The same if the grace period had this many days.</summary>
    public bool IsOverWith(int graceDays, DateOnly today) => DaysLeft(today) is { } left && -left > graceDays;

    /// <summary>To its last day: 0 on that day, and below 0 after it.</summary>
    public int? DaysLeft(DateOnly today) => EndDate?.DayNumber - today.DayNumber;

    /// <summary>The last day that a session can be planned for: the last one of the grace period. Null on a Draft. Nothing limits the end date, so it
    /// stays some weeks before the last date there is.</summary>
    public DateOnly? LastSessionDay => LastSessionDayOf(EndDate, GraceDays);

    /// <summary>The same for who has read no more than this of an IEP.</summary>
    /// <param name="endDate">Null on a Draft.</param>
    public static DateOnly? LastSessionDayOf(DateOnly? endDate, int graceDays) =>
        endDate is { } end ? DateOnly.FromDayNumber(Math.Min(end.DayNumber + graceDays, DateOnly.MaxValue.DayNumber - 30)) : null;

    /// <summary>The services without an end date of their own go along: theirs is read from here.</summary>
    public IReadOnlyList<IepChange> ChangeEndDate(DateOnly next, DateTimeOffset now)
    {
        if (next == EndDate)
        {
            return [];
        }

        IepChange change = new("endDate", IepValue.Of(EndDate), IepValue.Of(next));
        EndDate = next;
        return Changed([change], now);
    }

    /// <summary>Its dates stay as they were.</summary>
    /// <param name="reason">Only of a cancel.</param>
    /// <param name="by">Null when it ends by itself.</param>
    public IReadOnlyList<IepChange> End(IepEndKind how, string? reason, Guid? by, DateTimeOffset now)
    {
        IepStatus next = how == IepEndKind.Cancelled ? IepStatus.Cancelled : IepStatus.Completed;
        IepChange status = new("status", IepValue.Of(Status.ToString()), IepValue.Of(next.ToString()));
        IepChange why = reason is null ? new("how", null, IepValue.Of(how.ToString())) : new("reason", null, IepValue.Of(reason));
        (Status, EndedHow, EndedAt, EndedBy, CancelReason) = (next, how, now, by, reason);
        return Changed([status, why], now);
    }

    /// <summary>Undoes the end of an IEP that was Active before. What the end rejected stays rejected. The guardians see the parts that were
    /// confirmed, also of one that was Cancelled.</summary>
    /// <param name="endedOn">The day it ended, in the branch of the student.</param>
    public IReadOnlyList<IepChange> Reopen(DateOnly nextEnd, string reason, DateOnly endedOn, DateTimeOffset now)
    {
        IepChange[] changes =
        [
            new("status", IepValue.Of(Status.ToString()), IepValue.Of(nameof(IepStatus.Active))),
            new("endDate", IepValue.Of(EndDate), IepValue.Of(nextEnd)),
            new("endedOn", IepValue.Of(endedOn), null),
            new("how", IepValue.Of(EndedHow.ToString()), null),
            new("cancelReason", IepValue.Of(CancelReason), null),
            new("reason", null, IepValue.Of(reason)),
        ];
        (Status, EndDate, IsCancelledShown, ReopenedAt) = (IepStatus.Active, nextEnd, false, now);
        (EndedHow, EndedAt, EndedBy, CancelReason) = (null, null, null, null);
        return Changed([.. changes.Where(c => c.Before != c.After)], now);
    }
}
