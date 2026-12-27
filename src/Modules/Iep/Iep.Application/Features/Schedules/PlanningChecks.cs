using Education.Contracts;
using Iep.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>Reads what the checks of a planned day go by. It is the one place for them: placing, changing and approving in the Class Schedule, the days that it
/// disables, and a planned date that is set from the IEP. However many sessions and days, it is the same number of queries.</summary>
internal sealed class PlanningChecks(IBranchResources resources)
{
    /// <param name="today">In the branch.</param>
    /// <param name="days">Every day in a row that is asked about.</param>
    /// <param name="scheduled">What stands on these days in the branch.</param>
    /// <param name="teacherIds">Every teacher that is asked about.</param>
    public async Task<PlanningDays> OfAsync(
        Guid branchId, DateOnly today, IReadOnlyList<BranchCalendarDay> days, IEnumerable<ScheduledSession> scheduled, IEnumerable<Guid> teacherIds,
        CancellationToken ct) =>
        new(
            today, days, await resources.GetAbsencesAsync(branchId, teacherIds, days[0].Date, days[^1].Date, ct),
            await resources.GetActiveRoomsAsync(branchId, ct), [.. scheduled.Select(s => s.Minutes).OfType<DayMinutes>()]);
}
