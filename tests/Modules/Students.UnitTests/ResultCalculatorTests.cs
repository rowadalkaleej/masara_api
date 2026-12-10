using Students.Domain.Scores;
using C = Students.Domain.Scores.ResultCalculator;

namespace Students.UnitTests;

/// <summary>The three result layouts of the student file (S14), with made-up marks on the file's scales.</summary>
public class ResultCalculatorTests
{
    private static readonly IReadOnlyList<C.Band> Grades =
    [
        new(90, 4, Guid.Parse("00000000-0000-0000-0000-000000000001")),
        new(80, 3, Guid.Parse("00000000-0000-0000-0000-000000000002")),
        new(70, 2, Guid.Parse("00000000-0000-0000-0000-000000000003")),
        new(60, 1, Guid.Parse("00000000-0000-0000-0000-000000000004")),
        new(0, 0, Guid.Parse("00000000-0000-0000-0000-000000000005")),
    ];

    private static C.Component M(decimal max, decimal? mark, bool absent = false, bool exempt = false) => new(max, mark, absent, exempt);

    [Fact]
    public void LayoutA_SumsTheTermComponents_AndWeighsTheAverageByCreditHours()
    {
        C.Subject math = new(C.TermAverages, 100, 60, 1.5m, null, [M(30, 27), M(30, 28), M(40, 36)]);
        C.Subject art = new(C.TermAverages, 100, 60, 0.5m, null, [M(30, 21), M(30, 20), M(40, 29)]);

        C.SubjectOutcome m = C.Calculate(math, Grades);
        Assert.Equal(91m, m.Mark);
        Assert.Equal(4m, m.Points);
        Assert.True(m.Passed);
        Assert.True(m.Complete);

        C.YearOutcomeSummary year = C.Summarize([math, art], Grades);
        Assert.Equal(85.75m, year.Average); // (91 × 1.5 + 70 × 0.5) / 2
        Assert.Equal(3.5m, year.Gpa);       // (4 × 1.5 + 2 × 0.5) / 2
        Assert.Equal(Grades[1].Id, year.GeneralGradeId);
        Assert.Null(year.TotalWeighted);
        Assert.True(year.AllPassed);
    }

    [Fact]
    public void LayoutB_MultipliesByTheWeight_AndTheAverageIsTheWeightedPercent()
    {
        C.Subject arabic = new(C.WeightedMarks, 100, 50, null, 4, [M(100, 95)]);
        C.Subject science = new(C.WeightedMarks, 100, 50, null, 2, [M(100, 40)]);

        Assert.Equal(380m, C.Calculate(arabic, Grades).WeightedMark);
        C.YearOutcomeSummary year = C.Summarize([arabic, science], Grades);
        Assert.Equal(460m, year.TotalWeighted);
        Assert.Equal(76.67m, year.Average); // 460 / 600
        Assert.False(year.AllPassed);        // science below its pass mark
        Assert.Null(year.Gpa);
    }

    [Fact]
    public void Absent_CountsAsZero_Exempt_IsLeftOut_AndMissingMarksAreIncomplete()
    {
        C.Subject absent = new(C.TermAverages, 100, 60, null, null, [M(30, 30), M(30, null, absent: true), M(40, 40)]);
        Assert.Equal(70m, C.Calculate(absent, Grades).Mark);

        C.Subject exempt = new(C.TermAverages, 100, 60, null, null, [M(30, 30), M(30, null, exempt: true), M(40, 40)]);
        Assert.Equal(100m, C.Calculate(exempt, Grades).Mark);

        C.Subject missing = new(C.TermAverages, 100, 60, null, null, [M(30, 25), M(30, null), M(40, null)]);
        Assert.False(C.Calculate(missing, Grades).Complete);
    }

    [Fact]
    public void LayoutC_HasNoMarks_AndStaysOutOfTheAverage()
    {
        C.Subject levels = new(C.MasteryLevels, 100, 60, null, null, []);
        C.Subject math = new(C.TermAverages, 100, 60, null, null, [M(100, 80)]);
        Assert.Null(C.Calculate(levels, Grades).Mark);
        Assert.Equal(80m, C.Summarize([levels, math], Grades).Average);
    }

    [Fact]
    public void ScoreEntry_GoesBackToDraft_WhenChangedAfterSubmit_AndPublishesOnlyWhenApproved()
    {
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        var score = SubjectScore.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Assert.True(score.Set(25, false, false, null, now));
        Assert.True(score.Submit());
        Assert.True(score.Set(26, false, false, null, now));
        Assert.Equal(ScoreStatus.Draft, score.Status);
        Assert.False(score.Publish(now));
        Assert.True(score.Approve(null, now));
        Assert.True(score.Publish(now));
        Assert.False(score.Set(26, false, false, null, now));
    }
}
