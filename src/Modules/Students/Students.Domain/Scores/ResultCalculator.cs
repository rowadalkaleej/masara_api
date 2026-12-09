namespace Students.Domain.Scores;

/// <summary>
/// The year-result arithmetic of the three layouts (S14), from the subject scale (S15). Calculated, not stored per
/// subject:
/// <list type="bullet">
/// <item>A (term averages): the yearly mark is the sum of the term components, scaled to the maximum mark; its
/// points come from the general grade of its percent; the year average is weighted by credit hours and the GPA is
/// the credit-weighted mean of the points.</item>
/// <item>B (weighted marks): the weighted mark is the mark times the subject weight; the total of weighted marks
/// and the percent (total over the weighted maximum) follow.</item>
/// <item>C (mastery levels): no marks; the subject is left out of the average.</item>
/// </list>
/// Absent counts as 0; exempt components and subjects are left out. Values are rounded to 2 decimals.
/// </summary>
internal static class ResultCalculator
{
    public const string TermAverages = "TermAverages";
    public const string WeightedMarks = "WeightedMarks";
    public const string MasteryLevels = "MasteryLevels";

    internal sealed record Component(decimal MaxMark, decimal? Mark, bool IsAbsent, bool IsExempt)
    {
        public bool HasValue => Mark is not null || IsAbsent || IsExempt;
    }

    internal sealed record Subject(string Layout, decimal MaxMark, decimal PassMark, decimal? CreditHours, decimal? Weight, IReadOnlyList<Component> Components);

    internal sealed record Band(decimal MinPercent, decimal Points, Guid Id);

    internal sealed record SubjectOutcome(decimal? Mark, decimal? Percent, decimal? WeightedMark, decimal? Points, bool? Passed, bool Complete);

    internal sealed record YearOutcomeSummary(decimal? TotalWeighted, decimal? Average, decimal? Gpa, Guid? GeneralGradeId, bool AllPassed, bool Complete);

    public static SubjectOutcome Calculate(Subject s, IReadOnlyList<Band> grades)
    {
        List<Component> counted = [.. s.Components.Where(c => !c.IsExempt)];
        bool complete = s.Components.All(c => c.HasValue);
        if (s.Layout == MasteryLevels || counted.Count == 0 || !counted.Any(c => c.Mark is not null || c.IsAbsent))
        {
            return new(null, null, null, null, null, s.Layout == MasteryLevels || complete);
        }

        decimal max = counted.Sum(c => c.MaxMark);
        decimal sum = counted.Sum(c => c.Mark ?? 0);
        decimal mark = max == 0 ? 0 : Round(sum / max * s.MaxMark);
        decimal percent = s.MaxMark == 0 ? 0 : Round(mark / s.MaxMark * 100);
        bool passed = mark >= s.PassMark;
        return s.Layout == WeightedMarks
            ? new(mark, percent, Round(mark * (s.Weight ?? 1)), null, passed, complete)
            : new(mark, percent, null, BandOf(percent, grades)?.Points, passed, complete);
    }

    public static YearOutcomeSummary Summarize(IReadOnlyList<Subject> subjects, IReadOnlyList<Band> grades)
    {
        decimal weightedSum = 0, weights = 0, pointsSum = 0, credits = 0, totalWeighted = 0, weightedMax = 0;
        bool anyB = false, anyA = false, allPassed = true, complete = true;
        foreach (Subject s in subjects)
        {
            SubjectOutcome o = Calculate(s, grades);
            complete &= o.Complete;
            if (o.Percent is not { } percent)
            {
                continue;
            }

            allPassed &= o.Passed == true;
            if (s.Layout == WeightedMarks)
            {
                anyB = true;
                decimal w = s.Weight ?? 1;
                totalWeighted += o.WeightedMark ?? 0;
                weightedMax += s.MaxMark * w;
                weightedSum += percent * w;
                weights += w;
            }
            else
            {
                anyA = true;
                decimal credit = s.CreditHours ?? 1;
                weightedSum += percent * credit;
                weights += credit;
                pointsSum += (o.Points ?? 0) * credit;
                credits += credit;
            }
        }

        decimal? average = weights == 0 ? null : anyB && !anyA && weightedMax > 0 ? Round(totalWeighted / weightedMax * 100) : Round(weightedSum / weights);
        return new(
            anyB ? Round(totalWeighted) : null,
            average,
            anyA && credits > 0 ? Round(pointsSum / credits) : null,
            average is { } a ? BandOf(a, grades)?.Id : null,
            allPassed,
            complete);
    }

    /// <summary>The band whose lower bound is the highest one at or below <paramref name="percent"/>.</summary>
    public static Band? BandOf(decimal percent, IReadOnlyList<Band> bands) =>
        bands.Where(b => b.MinPercent <= percent).MaxBy(b => b.MinPercent);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
