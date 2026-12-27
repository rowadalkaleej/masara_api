using Education.Contracts;

namespace Iep.Application.Features.Ieps;

/// <param name="YearEnd">Null when no academic year is current. Then there are no terms either.</param>
/// <param name="Terms">The regular ones, by sequence, also those that are over.</param>
internal sealed record CurrentCalendar(DateOnly? YearEnd, IReadOnlyList<TermSummary> Terms);

/// <summary>The current academic year and its terms. Education has one calendar for every branch, so it is that of the branch.</summary>
internal sealed class CalendarReads(IEducationDirectory education)
{
    public async Task<CurrentCalendar> CurrentAsync(CancellationToken ct) =>
        await education.GetCurrentYearAsync(ct) is { } year
            ? new CurrentCalendar((await education.GetYearsAsync([year], ct)).Single().EndDate, await education.GetTermsAsync(year, ct))
            : new CurrentCalendar(null, []);
}
