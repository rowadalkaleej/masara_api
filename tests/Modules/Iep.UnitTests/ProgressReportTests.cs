using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;

namespace Iep.UnitTests;

/// <summary>What a progress report says of a skill and of the sessions, as they stood on the last day of its period.</summary>
public sealed class ProgressReportTests
{
    private const string Why = "يتقن المهارة في البيت.";

    /// <summary>10 to 20 January. The objective is a rating from 4 to 10 now.</summary>
    private static readonly ReportPeriod Period = new(Day(10), Day(20));

    private readonly IepObjective objective = IepObjective.Of(
        Guid.CreateVersion7(), Guid.CreateVersion7(),
        new PickedObjective(
            Guid.CreateVersion7(), new ObjectiveWords(new("ينظر", "Looks"), new(null, null), new(null, null)), MeasurementType.Rating, 10, null, null, 3, true, true, null,
            null, []), [], null, DateTimeOffset.UnixEpoch);

    public ProgressReportTests() => objective.CorrectBaseline(4, Day(1), "أعيد القياس.");

    [Theory]
    [InlineData("39", "JustStarting", 1)]
    [InlineData("39.99", "JustStarting", 1)]
    [InlineData("40", "Progressing", 2)]
    [InlineData("59", "Progressing", 2)]
    [InlineData("60", "Progressing", 3)]
    [InlineData("79", "Progressing", 3)]
    [InlineData("80", "CloseToMastery", 4)]
    [InlineData("100", "CloseToMastery", 4)]
    public void TheWordAndTheSteps_GoByThePercent_AndTheFifthStepIsForAMasteredOneOnly(string percent, string word, int steps)
    {
        decimal exact = decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture);

        Assert.All([IepObjectiveStatus.InProgress, IepObjectiveStatus.RuleMet], s => Assert.Equal((word, steps), Shown(ProgressStep.Of(s, exact))));
        Assert.Equal(("Mastered", 5), Shown(ProgressStep.Of(IepObjectiveStatus.Mastered, exact)));

        static (string, int?) Shown(ProgressStep step) => (step.Word.ToString(), step.Steps);
    }

    [Fact]
    public void WithoutAPercent_ThereIsNoBar() =>
        Assert.Equal(new ProgressStep(ProgressWord.Progressing, null), ProgressStep.Of(IepObjectiveStatus.InProgress, null));

    [Fact]
    public void WhatCameAfterThePeriod_IsNotInIt()
    {
        // From the 21st on the target is 8, and somebody corrected the baseline from 2.
        ObjectiveStory story = Story(masteries: [Mastered(1, 21)], targets: [new(Day(21), 10, 8)], baselines: [new(Day(21), 2, 4)]);

        ReportSkill skill = In(story, (12, 6), (21, 10));

        Assert.Equal(SkillStatus.InProgress, skill.Status);
        Assert.Empty(skill.Changes!);
        Assert.Equal((ProgressWord.Progressing, 2), (skill.Progress!.Word, skill.Progress.Steps)); // 6 is half of the way from 2 to 10
        Assert.Equal((10m, 2m, 6m), (skill.Progress.Target, skill.Progress.Baseline!.Value, skill.Progress.Now!.Value));
        Assert.Equal([new ReportResult(6, Day(12))], skill.Progress.Points);
        Assert.False(story.WasMasteredIn(Period));
    }

    [Fact]
    public void TheDayOfTheBaseline_AndTheDirection_AreThoseOfTheLastDay_AlsoWhenTheyChangedTwice()
    {
        ObjectiveStory story = Story(baselines: [new(Day(12), 1, 2), new(Day(21), 2, 4)]) with
        {
            BaselineDays = [new(Day(12), Day(2), Day(3)), new(Day(21), Day(3), Day(1))],
            Directions = [new(Day(21), "LowerIsBetter", null)],
        };

        ReportProgress progress = In(story, (12, 6)).Progress!;

        Assert.Equal((new ReportResult(2, Day(3)), "LowerIsBetter"), (progress.Baseline, progress.Direction));

        // Nothing changed since the period.
        progress = In(Story(), (12, 6)).Progress!;
        Assert.Equal((new ReportResult(4, Day(1)), "HigherIsBetter"), (progress.Baseline, progress.Direction));
    }

    [Fact]
    public void AResult_CountsByTheMinimumOfAttemptsOfTheLastDay()
    {
        var percent = IepObjective.Of(
            Guid.CreateVersion7(), Guid.CreateVersion7(),
            new PickedObjective(
                Guid.CreateVersion7(), new ObjectiveWords(new("يجيب", "Answers"), new(null, null), new(null, null)), MeasurementType.PercentCorrect, 80, null, null, 3, true,
                true, null, null, []), [], null, DateTimeOffset.UnixEpoch);
        ObjectiveResult eightOfTen = Result(12, 0) with { Value = new ResultValue(null, null, 8, 10, null, null) };
        ObjectiveStory now = new(percent, null, null, [], [], []);

        Assert.NotNull(Tell(now, [eightOfTen])!.Progress!.Start);
        Assert.Null(Tell(now with { Minimums = [new(Day(21), 20, 5)] }, [eightOfTen])!.Progress!.Start);
    }

    [Theory]
    [InlineData("5:8 5:9 7:12 8:15", 5, 9, 8)] // the last one from before the period
    [InlineData("5:12 7:15", 5, 12, 7)] // else the first one in it
    public void TheResultAtTheStart_IsTheLastOneBeforeThePeriod_ElseTheFirstInIt(string results, int start, int startDay, int now)
    {
        (int, int)[] held = [.. results.Split(' ').Select(r => r.Split(':')).Select(r => (int.Parse(r[1], null), int.Parse(r[0], null)))];

        ReportProgress progress = In(Story(), held).Progress!;

        Assert.Equal((new ReportResult(start, Day(startDay)), (decimal)now), (progress.Start, progress.Now!.Value));
    }

    [Fact]
    public void WithoutAResultThatCounts_TheStartIsTheBaseline()
    {
        // It was mastered with a reason and without a session.
        ReportProgress progress = In(Story(masteries: [Mastered(1, 12)])).Progress!;

        Assert.Equal((new ReportResult(4, Day(1)), null), (progress.Start, progress.Now));
    }

    [Fact]
    public void AMasteryInThePeriod_IsToldWithItsReason_AlsoWhenItWasReopenedLater()
    {
        ObjectiveStory story = Story(masteries: [Mastered(1, 12, Why), Reopened(1, 25)]);

        ReportSkill skill = In(story, (11, 6));

        Assert.Equal((SkillStatus.Mastered, 5, true), (skill.Status, skill.Progress!.Steps, story.WasMasteredIn(Period)));
        Assert.Equal([new ReportChange(ReportChangeKind.Mastered, Day(12), null, null, Why)], skill.Changes);
        Assert.False(Story(masteries: [Mastered(1, 5)]).WasMasteredIn(Period));
        Assert.False(Story(masteries: [Mastered(1, 12), Reopened(1, 15)]).WasMasteredIn(Period));
    }

    [Fact]
    public void AChangedTarget_IsToldWithBothValuesAndItsOwnReason_AndWithoutOneWhenNobodyWasAsked()
    {
        ReportSkill skill = In(Story(targets: [new(Day(5), 6, 8, "قبل الفترة"), new(Day(15), 8, 9), new(Day(16), 9, 10, Why)]), (12, 6));

        Assert.Equal(
            [
                new ReportChange(ReportChangeKind.TargetChanged, Day(15), 8, 9, null), new ReportChange(ReportChangeKind.TargetChanged, Day(16), 9, 10, Why),
            ], skill.Changes);
    }

    [Theory]
    [InlineData(9, null)]
    [InlineData(10, "Stopped")]
    [InlineData(20, "Stopped")]
    [InlineData(21, "InProgress")]
    public void AStoppedOne_IsThereFromTheDayItWasStopped_AndNotInALaterPeriod(int stoppedOn, string? status)
    {
        objective.Stop("لم يعد مناسبا.", [], Guid.CreateVersion7(), default);

        ReportSkill? skill = Tell(Story() with { StoppedOn = Day(stoppedOn) }, (8, 6));

        Assert.Equal(status, skill?.Status.ToString());
        Assert.Equal(status == "Stopped", skill?.Changes!.Any(c => c is { Kind: ReportChangeKind.Stopped, Reason: "لم يعد مناسبا." }) == true);
        Assert.Equal(status == "InProgress", skill?.Progress is not null);
    }

    [Fact]
    public void OneThatWasAddedAfterThePeriod_IsNotInIt()
    {
        Assert.Null(Tell(Story() with { AddedOn = Day(21) }));
        Assert.Equal(SkillStatus.NotStarted, In(Story() with { AddedOn = Day(20) }).Status);
    }

    [Fact]
    public void AFollowUpCheck_Holds_OrIsWorkedOnAgain_AndOtherwiseNothingIsSaidOfIt()
    {
        MasteryTurn mastered = Mastered(1, 5);
        Assert.Equal(ReportCheck.Holding, CheckOf(Story(masteries: [mastered]), 15, 10));
        Assert.Equal(ReportCheck.WorkedOnAgain, CheckOf(Story(masteries: [mastered, Reopened(1, 16)]), 15, 5));

        // It did not reach the target, and no Supervisor reopened the skill. And one of an earlier period.
        Assert.Null(CheckOf(Story(masteries: [mastered]), 15, 5));
        Assert.Null(CheckOf(Story(masteries: [mastered]), 9, 10));

        // It counts in nothing else.
        Assert.Null(Tell(Story(masteries: [mastered]), [Result(15, 10, 1)])!.Progress!.Now);

        static ReportCheck? CheckOf(ObjectiveStory story, int day, int score) => Tell(story, [Result(3, 8), Result(day, score, 1)])!.Progress!.Check;
    }

    [Fact]
    public void WithoutTheProgress_OnlyTheNameTheStatusAndTheCommentAreTold()
    {
        ReportSkill skill = Story(masteries: [Mastered(1, 12, Why)]).In(Period, [Result(11, 6)], showsProgress: false, "أحسنت.")!;

        Assert.Equal(new ReportSkill(objective.Id, new("ينظر", "Looks"), SkillStatus.Mastered, null, null, "أحسنت."), skill);
    }

    [Fact]
    public void TheSessionsLine_AddsUp_AndLeavesOutOtherDaysAndWhatWasPlannedForAfterTheEnd()
    {
        var line = ReportSessions.Of(Period,
        [
            new(SessionStatus.Complete, Day(10), Day(2), null, null), new(SessionStatus.Complete, Day(20), null, null, null),
            new(SessionStatus.Complete, Day(21), Day(15), null, null), // held after the period
            new(SessionStatus.NotHeld, null, Day(12), NotHeldReason.StudentAbsent, Day(30)), new(SessionStatus.NotHeld, null, null, NotHeldReason.StudentAbsent, Day(13)),
            new(SessionStatus.NotHeld, null, Day(14), NotHeldReason.Other, Day(14)), new(SessionStatus.NotHeld, null, null, NotHeldReason.SchoolClosed, Day(22)),
            // The IEP ended on the 15th. Nobody recorded the first two. The others were never to be held, had no day, or are of another period.
            new(SessionStatus.NotHeld, null, Day(11), NotHeldReason.IepEnded, Day(15)), new(SessionStatus.NotHeld, null, Day(15), NotHeldReason.IepEnded, Day(15)),
            new(SessionStatus.NotHeld, null, Day(16), NotHeldReason.IepEnded, Day(15)), new(SessionStatus.NotHeld, null, null, NotHeldReason.IepEnded, Day(15)),
            new(SessionStatus.NotHeld, null, Day(9), NotHeldReason.IepEnded, Day(15)),
            new(SessionStatus.Draft, Day(18), null, null, null), new(SessionStatus.Incomplete, null, Day(19), null, null),
            new(SessionStatus.Planned, null, Day(20), null, null), new(SessionStatus.Planned, null, Day(21), null, null), new(SessionStatus.Planned, null, null, null, null),
        ]);

        Assert.Equal((2, 3, 2, 3, 10), (line.Held, line.NotHeld, line.BeingCompleted, line.NotRecorded, line.Total));
        Assert.Equal([new(NotHeldReason.StudentAbsent, 2), new(NotHeldReason.Other, 1)], line.Reasons);
    }

    [Fact]
    public void WhatIsStored_IsReadAsItWas_AndTheFingerprintFollowsEveryChange()
    {
        ReportContent content = new(
            Period, new ReportStudent("سالم", null, "Male"), new ReportHeadline(0, 1), "رسالة", [In(Story(targets: [new(Day(15), 8, 10)]), (12, 6))],
            [new(new("ينظر", "Looks"), new(null, "Look at him"))], ReportSessions.Of(Period, []));

        ReportContent read = ReportSnapshot.Read(ReportSnapshot.Of(content, new ReportPerson("هدى", null), []).ToJson()).Content;

        Assert.Equal(content.Fingerprint(), read.Fingerprint());
        Assert.NotEqual(content.Fingerprint(), (content with { Message = "رسالة أخرى" }).Fingerprint());
        Assert.NotEqual(content.Fingerprint(), (content with { AtHome = null }).Fingerprint());
    }

    [Fact]
    public void AFinalReport_StartsAtTheBaseline_WhateverTheSessionsSay()
    {
        ReportProgress progress = Story().In(Period, [Result(12, 6), Result(15, 7)], showsProgress: true, null, startsAtBaseline: true)!.Progress!;

        Assert.Equal((new ReportResult(4, Day(1)), 7m), (progress.Start, progress.Now!.Value));
    }

    [Theory]
    [InlineData(5, 25, "10-20")]
    [InlineData(12, 25, "12-20")]
    [InlineData(5, 15, "10-15")]
    [InlineData(20, 25, "20-20")]
    [InlineData(5, 9, null)] // the IEP ended before the term began
    [InlineData(21, 25, null)]
    public void ATermReport_IsAboutTheDaysThatTheTermAndTheIepShare(int iepStart, int iepEnd, string? days)
    {
        ReportPeriod? period = TermReport.PeriodOf(Day(10), Day(20), Day(iepStart), Day(iepEnd));

        Assert.Equal(days, period is null ? null : $"{period.FirstDay.Day}-{period.LastDay.Day}");
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(11, true)]
    [InlineData(24, true)]
    [InlineData(25, false)]
    public void ATermReport_IsDueFromTheDayAfterTheTerm_ForFourteenDays(int today, bool isDue) => Assert.Equal(isDue, TermReport.IsDue(Day(10), Day(today)));

    [Theory]
    [InlineData(null, true)] // still Active
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(11, true)]
    public void ATermReport_IsForAnIepThatWasActiveOnTheLastDayOfTheTerm(int? endedOn, bool covers) =>
        Assert.Equal(covers, TermReport.Covers(Day(10), endedOn is { } day ? Day(day) : null));

    [Fact]
    public void AChangeOfASession_ChangesAReport_OnlyByItsDayOrAResultThatCounts()
    {
        KeptRecord before = Kept(12, new ResultValue(5, null, null, null, null, null));

        Assert.True(Period.IsChangedBy(before, Kept(12, new ResultValue(6, null, null, null, null, null))));
        Assert.True(Period.IsChangedBy(before, Kept(13, before.Results[0].Value)));
        Assert.True(Period.IsChangedBy(before, Kept(21, before.Results[0].Value))); // out of the period
        Assert.True(Period.IsChangedBy(before, before with { Results = [] }));
        Assert.False(Period.IsChangedBy(before, Kept(12, before.Results[0].Value with { Note = "ملاحظة" })));
        Assert.False(Period.IsChangedBy(before, before with { Details = before.Details with { ActualMinutes = 30, SessionNote = "ملاحظة" } }));
        Assert.False(Period.IsChangedBy(Kept(21, before.Results[0].Value), Kept(22, new ResultValue(6, null, null, null, null, null))));

        KeptRecord Kept(int day, ResultValue value) => new(new SessionDetails(Day(day), 45, null, null), [KeptResult.Of(objective, value, null)]);
    }

    /// <summary>A published Final report whose IEP was reopened, by what the IEP is now and whether a Draft follows the report.</summary>
    [Theory]
    [InlineData("Active", false, "iep.reports.iep_reopened", true)]
    [InlineData("Completed", true, "iep.reports.new_version_exists", true)]
    [InlineData("Completed", false, null, false)]
    [InlineData("Cancelled", false, "iep.reports.active_or_completed_only", false)]
    public void AfterAReopening_ANewFinalReportComes_UntilTheIepEndedWithoutOne(string iep, bool hasDraft, string? refusal, bool comes)
    {
        IepStatus status = Enum.Parse<IepStatus>(iep);
        Guid? draft = hasDraft ? Guid.CreateVersion7() : null;
        var report = ProgressReport.Of(Guid.CreateVersion7(), ReportKind.Final, null, Period, null, At(20));
        ReportContent content = new(Period, new ReportStudent("سالم", null, null), null, "رسالة", null, null, null);
        report.Publish(ReportSnapshot.Of(content, new ReportPerson("هدى", null), []), Guid.CreateVersion7(), At(20));
        Assert.False(report.AwaitsNewFinal(draft, status));

        report.MarkIepReopened("عاد الطالب.", At(21));

        Assert.Equal((refusal, comes), (report.NextVersionRefusal(draft, status)?.Code, report.AwaitsNewFinal(draft, status)));

        report.Replace(At(22));
        Assert.False(report.AwaitsNewFinal(draft, status));
    }

    private static DateOnly Day(int day) => new(2030, 1, day);

    private static DateTimeOffset At(int day) => new(2030, 1, day, 9, 0, 0, TimeSpan.Zero);

    private static MasteryTurn Mastered(int number, int day, string? reason = null) => new(true, number, At(day), Day(day), reason);

    private static MasteryTurn Reopened(int number, int day) => new(false, number, At(day), Day(day), null);

    private static ObjectiveResult Result(int day, int score, int? check = null) =>
        new(Guid.CreateVersion7(), Day(day), day, new ResultValue(score, null, null, null, null, null), At(day), At(day), check);

    private ObjectiveStory Story(MasteryTurn[]? masteries = null, ValueTurn[]? targets = null, ValueTurn[]? baselines = null) =>
        new(objective, null, null, masteries ?? [], targets ?? [], baselines ?? []);

    private static ReportSkill In(ObjectiveStory story, params (int Day, int Score)[] results) => Tell(story, results)!;

    private static ReportSkill? Tell(ObjectiveStory story, params (int Day, int Score)[] results) => Tell(story, [.. results.Select(r => Result(r.Day, r.Score))]);

    private static ReportSkill? Tell(ObjectiveStory story, ObjectiveResult[] results) => story.In(Period, results, showsProgress: true, null);
}
