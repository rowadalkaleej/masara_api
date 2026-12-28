namespace Iep.Domain.Reports;

/// <summary>When the system prepares the report of a term, and about which days.</summary>
internal static class TermReport
{
    /// <summary>How long after the last day of the term it is still prepared.</summary>
    public const int DaysAfter = 14;

    /// <param name="today">In the branch of the student.</param>
    public static bool IsDue(DateOnly termEnd, DateOnly today) => today > termEnd && today <= termEnd.AddDays(DaysAfter);

    /// <summary>Whether the IEP was Active on the last day of the term. One that ended that day counts, and so does one that ended since: it can have ended by
    /// itself before anybody looked at the term.</summary>
    /// <param name="endedOn">The day on which it ended, in the branch of the student; null while it is Active.</param>
    public static bool Covers(DateOnly termEnd, DateOnly? endedOn) => endedOn is null || endedOn >= termEnd;

    /// <summary>The days that the term and the IEP share.</summary>
    /// <param name="iepEnd">The last day that a session of it can have.</param>
    /// <returns>Null when they share none.</returns>
    public static ReportPeriod? PeriodOf(DateOnly termStart, DateOnly termEnd, DateOnly iepStart, DateOnly iepEnd)
    {
        ReportPeriod period = new(iepStart > termStart ? iepStart : termStart, iepEnd < termEnd ? iepEnd : termEnd);
        return period.LastDay < period.FirstDay ? null : period;
    }
}
