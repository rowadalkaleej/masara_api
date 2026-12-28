using Iep.Domain.Ieps;

namespace Iep.UnitTests;

/// <summary>The rule for an objective that has no session for some time (glossary: Needs review). It counts from the 1st, and D is 7.</summary>
public sealed class ReviewRulesTests
{
    private static readonly ObjectiveProgress None = ObjectiveProgress.Of(
        new ProgressTerms(LowerIsBetter: false, Baseline: null, Target: null, MinimumAttempts: null, MasterySessions: 3, MasteryConsecutive: true), []);

    /// <summary>The days are of one month; 0 is for none.</summary>
    [Theory]
    [InlineData(0, 0, 0, 7, false)]
    [InlineData(0, 0, 0, 8, true)] // without a session
    [InlineData(5, 0, 0, 11, false)]
    [InlineData(5, 0, 0, 12, true)]
    [InlineData(5, 9, 0, 15, false)] // the reopening was later
    [InlineData(5, 9, 0, 16, true)]
    [InlineData(5, 0, 10, 16, false)] // so was the answer or the dismissal
    [InlineData(5, 0, 10, 17, true)]
    [InlineData(12, 9, 10, 18, false)]
    [InlineData(12, 9, 10, 19, true)]
    public void TheDaysCount_FromTheLastSession_TheReopening_OrTheAnswer_WhicheverIsLast(int held, int reopened, int answered, int today, bool holds)
    {
        ReviewRules rules = new(Sessions: null, Days: 7, CountsFrom: On(1)!.Value, NotBefore: On(reopened));
        CountsAnew? anew = On(answered) is { } on ? new CountsAnew(new DateTimeOffset(on.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), on) : null;

        Assert.Equal(holds, rules.Holds(ReviewFlagKind.NoSession, None, On(held), anew, On(today)!.Value));
        Assert.False((rules with { Days = null }).Holds(ReviewFlagKind.NoSession, None, On(held), anew, On(28)!.Value));
    }

    private static DateOnly? On(int day) => day == 0 ? null : new DateOnly(2030, 3, day);
}
