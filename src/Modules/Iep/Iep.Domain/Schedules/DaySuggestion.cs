namespace Iep.Domain.Schedules;

/// <summary>A day of the week for a session that has none.</summary>
/// <param name="Fits">Nothing refuses the session there.</param>
/// <param name="TeacherMinutes">What the day of who would hold the session has already.</param>
/// <param name="HasService">The student has the same service on this day.</param>
internal sealed record DayToSuggest(DateOnly Day, bool Fits, int TeacherMinutes, bool HasService);

/// <summary>The one rule for the day that the Class Schedule suggests: the lightest one of who would hold the session, and of two the earlier.</summary>
internal static class DaySuggestion
{
    /// <returns>Null when there is none.</returns>
    public static DateOnly? Of(IEnumerable<DayToSuggest> days) =>
        days.Where(d => d.Fits && !d.HasService).OrderBy(d => d.TeacherMinutes).ThenBy(d => d.Day).Select(d => (DateOnly?)d.Day).FirstOrDefault();
}
