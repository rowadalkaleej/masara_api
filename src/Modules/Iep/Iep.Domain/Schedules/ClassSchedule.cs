namespace Iep.Domain.Schedules;

/// <summary>Stored and sent by name.</summary>
internal enum ClassScheduleStatus
{
    /// <summary>What it plans changes nothing, and only the Supervisors know of it.</summary>
    Draft,

    /// <summary>What it planned is on the sessions. From then on the week is the sessions that have a day in it.</summary>
    Approved,
}

/// <summary>The Class Schedule of a branch for one week (glossary: Class Schedule). It holds where the week stands and nothing of what is in it: a session
/// or a <see cref="SchedulePlace"/> belongs to a week by its day. Not audited: administrators read the audit log, and a Draft is for the Supervisors
/// alone.</summary>
internal sealed class ClassSchedule
{
    private ClassSchedule()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }

    /// <summary>The first school day that the week had when this was made. The school days can change later, so the week is found by the seven days that
    /// this one falls in.</summary>
    public DateOnly FirstDay { get; private set; }
    public ClassScheduleStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedBy { get; private set; }

    /// <summary>The last change of anything in the week. It moves the version.</summary>
    public DateTimeOffset ChangedAt { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>. An approval names it, so that nobody approves what they did not see.</summary>
    public uint Version { get; private set; }

    public bool IsApproved => Status == ClassScheduleStatus.Approved;

    public static ClassSchedule Of(Guid branchId, DateOnly firstDay, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(), BranchId = branchId, FirstDay = firstDay, Status = ClassScheduleStatus.Draft, CreatedAt = now, CreatedBy = by, ChangedAt = now,
    };

    public void Touch(DateTimeOffset now) => ChangedAt = now;

    public void Approve(Guid by, DateTimeOffset now)
    {
        if (IsApproved)
        {
            throw new InvalidOperationException(IepErrors.ScheduleAlreadyApproved.Description);
        }

        (Status, ApprovedBy, ApprovedAt, ChangedAt) = (ClassScheduleStatus.Approved, by, now, now);
    }
}
