namespace Iep.Domain.Schedules;

/// <summary>What comes next in the Class Schedule of a week. Sent by name.</summary>
internal enum ClassScheduleStep
{
    CopyPreviousWeek,

    /// <summary>With suggested days, because there is nothing to copy.</summary>
    Fill,
    ChooseDays,
    Approve,
}

internal static class ClassScheduleSteps
{
    /// <summary>The one rule for the next step; null when nothing is left to do.</summary>
    /// <param name="status">Null while the week has no Class Schedule.</param>
    /// <param name="isEmpty">No session and no place stands in the week.</param>
    /// <param name="canCopy">The week before has something for this one.</param>
    /// <param name="left">How many sessions are still to place.</param>
    public static ClassScheduleStep? Next(bool isOver, ClassScheduleStatus? status, bool isEmpty, bool canCopy, int left) =>
        isOver ? null
        : status == ClassScheduleStatus.Approved ? left > 0 ? ClassScheduleStep.ChooseDays : null
        : left == 0 ? ClassScheduleStep.Approve

        // An empty draft can be one that was copied or filled and for which no day was found.
        : !isEmpty || status is not null ? ClassScheduleStep.ChooseDays
        : canCopy ? ClassScheduleStep.CopyPreviousWeek
        : ClassScheduleStep.Fill;
}
