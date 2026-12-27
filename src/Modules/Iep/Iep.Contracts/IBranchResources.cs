namespace Iep.Contracts;

/// <summary>What other modules ask about a branch's Rooms, teachers and specialists when they plan a day.</summary>
public interface IBranchResources
{
    /// <summary>The Rooms that can be chosen, by name. A deactivated Room is not among them.</summary>
    Task<IReadOnlyList<RoomSummary>> GetActiveRoomsAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>Whether the teacher or specialist is marked absent in the branch on the date. Says nothing about other
    /// branches, nor about a Day off of the whole branch (Education's <c>IBranchCalendar</c>).</summary>
    Task<bool> IsTeacherAbsentAsync(Guid branchId, Guid teacherId, DateOnly date, CancellationToken ct = default);

    /// <summary>The same for many teachers and specialists and every date from <paramref name="from"/> to <paramref name="to"/>, both included: their
    /// absences in the branch that touch these dates. The number of people and dates does not change the number of queries.</summary>
    Task<IReadOnlyList<TeacherAbsenceSummary>> GetAbsencesAsync(
        Guid branchId, IEnumerable<Guid> teacherIds, DateOnly from, DateOnly to, CancellationToken ct = default);
}

public sealed record RoomSummary(Guid Id, string Name);

/// <param name="EndDate">Included; the start date for a single day.</param>
public sealed record TeacherAbsenceSummary(Guid TeacherId, DateOnly StartDate, DateOnly EndDate);
