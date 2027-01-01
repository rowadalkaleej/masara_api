using Education.Contracts;
using Iep.Application.Features.Schedules;
using Iep.Contracts;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;

namespace Iep.UnitTests;

/// <summary>Which day the Class Schedule suggests. It is Tuesday 15 January 2030, the branch has school from Sunday to Thursday for 100 minutes a day, and the
/// session takes 45.</summary>
public sealed class DaySuggestionTests
{
    private static readonly DateOnly Sunday = new(2030, 1, 13);
    private static readonly DateOnly Tuesday = new(2030, 1, 15);
    private static readonly DateOnly Wednesday = new(2030, 1, 16);
    private static readonly DateOnly Thursday = new(2030, 1, 17);

    private static readonly Guid Teacher = Guid.CreateVersion7();
    private static readonly Guid Student = Guid.CreateVersion7();

    /// <summary>A service without dates of its own.</summary>
    private static readonly SessionService AnyTime = SessionService.Add(
        Guid.CreateVersion7(), new SessionServiceTerms(new PickedEntry(Guid.Empty, "SPEECH", "نطق", "Speech"), ServiceMode.Both, 1, 45, IsGroup: false, null, null),
        Teacher, new IepValue(null, "محمد", "Mohamed"), Teacher, default).Service;

    private readonly SessionToPlan session = new(Guid.CreateVersion7(), Teacher, Student, 45, null);

    [Fact]
    public void TheLightestDay_Wins_AndOfTwoTheEarlier()
    {
        Assert.Equal(Thursday, DaySuggestion.Of([Day(Tuesday, 60), Day(Wednesday, 45), Day(Thursday, 30)]));
        Assert.Equal(Wednesday, DaySuggestion.Of([Day(Thursday, 30), Day(Tuesday, 60), Day(Wednesday, 30)]));
    }

    [Fact]
    public void ADayThatDoesNotFit_OrHasTheServiceAlready_IsNotSuggested_HoweverLightItIs()
    {
        Assert.Equal(Thursday, DaySuggestion.Of([Day(Tuesday, 0, fits: false), Day(Wednesday, 0, hasService: true), Day(Thursday, 50)]));
        Assert.Null(DaySuggestion.Of([Day(Tuesday, 0, fits: false), Day(Wednesday, 0, hasService: true)]));
        Assert.Null(DaySuggestion.Of([]));
    }

    [Fact]
    public void WhatFits_IsWhatThePlanningChecksSay()
    {
        // Sunday and Monday have passed, and the weekend is no school day.
        Assert.Equal(Tuesday, Days().SuggestedDay(session, AnyTime, []));
        Assert.Equal(Wednesday, Days().SuggestedDay(session, AnyTime, [Tuesday]));
        Assert.Equal(Wednesday, Days(dayOff: Tuesday).SuggestedDay(session, AnyTime, []));
        Assert.Equal(Thursday, Days(absences: [new TeacherAbsenceSummary(Teacher, Tuesday, Wednesday)]).SuggestedDay(session, AnyTime, []));
        Assert.Null(Days(dayOff: Thursday, absences: [new TeacherAbsenceSummary(Teacher, Tuesday, Wednesday)]).SuggestedDay(session, AnyTime, []));
        Assert.Null(Days().SuggestedDay(session with { LastDay = Tuesday }, AnyTime, [Tuesday]));

        // With somebody else the student has 60 minutes on Tuesday already.
        Assert.Equal(Wednesday, Days(planned: [Planned(Tuesday, 60, student: Student)]).SuggestedDay(session, AnyTime, []));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(null)]
    public void TheMinutesOfTheTeacher_SayWhichDayIsTheLightest_AndAGroupCountsOnce(int? length)
    {
        var group = Guid.CreateVersion7();
        DayMinutes[] planned =
        [
            Planned(Tuesday, 50, Teacher), Planned(Wednesday, 45, Teacher, group: group), Planned(Wednesday, 45, Teacher, group: group),
            Planned(Thursday, 20, Teacher), Planned(Thursday, 30, Teacher), Planned(Wednesday, 90),
        ];

        Assert.Equal(Wednesday, Days(length, planned: planned).SuggestedDay(session, AnyTime, []));
    }

    private static DayToSuggest Day(DateOnly day, int minutes, bool fits = true, bool hasService = false) => new(day, fits, minutes, hasService);

    private static DayMinutes Planned(DateOnly day, int minutes, Guid? teacher = null, Guid? student = null, Guid? group = null) =>
        new(Guid.CreateVersion7(), day, teacher ?? Guid.CreateVersion7(), student ?? Guid.CreateVersion7(), null, minutes, group);

    private static PlanningDays Days(int? length = 100, DateOnly? dayOff = null, TeacherAbsenceSummary[]? absences = null, DayMinutes[]? planned = null) =>
        new(
            Tuesday,
            [
                .. Enumerable.Range(-2, 7).Select(Sunday.AddDays)
                    .Select(d => new BranchCalendarDay(d, d.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday), d == dayOff ? "إجازة" : null, d == dayOff ? "Day off" : null, length) { DayOffId = d == dayOff ? Guid.NewGuid() : null }),
            ],
            absences ?? [], [], planned ?? []);
}
