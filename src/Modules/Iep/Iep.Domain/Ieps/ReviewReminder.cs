namespace Iep.Domain.Ieps;

/// <summary>The Supervisors were reminded that they can review an Active IEP, because a term is near its end. One row for each IEP and term: a
/// term whose end date is moved is still the same one. It is kept beside the IEP, so that a reminder does not change the version somebody is
/// editing.</summary>
internal sealed class ReviewReminder
{
    /// <summary>From the reminder to the last day of the term.</summary>
    public const int DaysBefore = 14;

    private ReviewReminder()
    {
    }

    public Guid IepId { get; private set; }
    public Guid TermId { get; private set; }

    /// <summary>The last day of the term when they were reminded.</summary>
    public DateOnly TermEnd { get; private set; }
    public DateTimeOffset RemindedAt { get; private set; }

    public static ReviewReminder For(Guid iepId, Guid termId, DateOnly termEnd, DateTimeOffset now) =>
        new() { IepId = iepId, TermId = termId, TermEnd = termEnd, RemindedAt = now };

    /// <summary>Whether a term that ends on <paramref name="termEnd"/> is near its end, its last day included.</summary>
    public static bool IsNear(DateOnly termEnd, DateOnly today) => today >= FirstDay(termEnd) && today <= termEnd;

    /// <summary>A review that is recorded from this day on is what the reminder asked for.</summary>
    public static DateOnly FirstDay(DateOnly termEnd) => termEnd.AddDays(-DaysBefore);
}
