using Education.Contracts;
using Iep.Application.Features.Schedules;
using Iep.Contracts;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using SharedKernel;

namespace Iep.UnitTests;

/// <summary>Which day and Room a session can have. It is Tuesday 15 January 2030, the branch has school from Sunday to Thursday for 100 minutes a day, and the
/// session takes 45.</summary>
public sealed class PlanningDaysTests
{
    private static readonly DateOnly Monday = new(2030, 1, 14);
    private static readonly DateOnly Tuesday = new(2030, 1, 15);
    private static readonly DateOnly Wednesday = new(2030, 1, 16);
    private static readonly DateOnly Thursday = new(2030, 1, 17);
    private static readonly DateOnly Friday = new(2030, 1, 18);

    private static readonly Guid Teacher = Guid.CreateVersion7();
    private static readonly Guid Student = Guid.CreateVersion7();
    private static readonly Guid Blue = Guid.CreateVersion7();
    private static readonly Guid Red = Guid.CreateVersion7();

    private readonly SessionToPlan session = new(Guid.CreateVersion7(), Teacher, Student, 45, null);

    [Fact]
    public void ADay_IsASchoolDayFromTodayOn_WithinTheIep()
    {
        PlanningDays days = Days(dayOff: Thursday);

        Assert.Equal("iep.sessions.day_past", Code(days.RefusalOf(session, Monday, null)));
        Assert.Null(days.RefusalOf(session, Tuesday, null));
        Assert.Null(days.RefusalOf(session, Wednesday, null));
        Error? off = days.RefusalOf(session, Thursday, null);
        Assert.Equal(("iep.sessions.day_off", "إجازة"), (Code(off), off!.Extensions!["dayOffName"]));
        Assert.Equal("iep.sessions.no_school_day", Code(days.RefusalOf(session, Friday, null)));

        SessionToPlan ending = session with { LastDay = Tuesday };
        Assert.Null(days.RefusalOf(ending, Tuesday, null));
        Assert.Equal("iep.sessions.day_after_end", Code(days.RefusalOf(ending, Wednesday, null)));
    }

    [Fact]
    public void AnAbsence_CountsForThatTeacher_OnEachOfItsDays()
    {
        PlanningDays days = Days(absences: [new TeacherAbsenceSummary(Teacher, Wednesday, Thursday)]);

        Assert.Null(days.RefusalOf(session, Tuesday, null));
        Assert.Equal("iep.sessions.teacher_absent", Code(days.RefusalOf(session, Wednesday, null)));
        Assert.Equal("iep.sessions.teacher_absent", Code(days.RefusalOf(session, Thursday, null)));
        Assert.Null(days.RefusalOf(session with { TeacherId = Guid.CreateVersion7() }, Wednesday, null));
    }

    [Theory]
    [InlineData(55, null)]
    [InlineData(56, "iep.sessions.teacher_full")]
    public void TheDayOfTheTeacher_FitsExactly_AndNotOneMinuteMore(int planned, string? code) =>
        Assert.Equal(code, Code(Days(planned: [Planned(Wednesday, planned, teacher: Teacher)]).RefusalOf(session, Wednesday, null)));

    [Theory]
    [InlineData(55, null)]
    [InlineData(56, "iep.sessions.student_full")]
    public void SoDoesTheDayOfTheStudent(int planned, string? code) =>
        Assert.Equal(code, Code(Days(planned: [Planned(Wednesday, planned, student: Student)]).RefusalOf(session, Wednesday, null)));

    [Theory]
    [InlineData(55, null)]
    [InlineData(56, "iep.sessions.room_full")]
    public void SoDoesTheDayOfTheRoom_AndTheOtherRoomsAreFree(int planned, string? code)
    {
        PlanningDays days = Days(planned: [Planned(Wednesday, planned, room: Blue)]);

        Assert.Equal(code, Code(days.RefusalOf(session, Wednesday, Blue)));
        Assert.Null(days.RefusalOf(session, Wednesday, Red));
        Assert.Null(days.RefusalOf(session, Wednesday, null));
        Assert.Null(days.RefusalOf(session, Thursday, Blue));
        Assert.Equal(code is null ? [] : [Blue], days.FullRooms(session, Wednesday));
    }

    [Fact]
    public void TheTotals_AddUpWhatStandsOnTheDay()
    {
        PlanningDays days = Days(planned:
        [
            Planned(Wednesday, 30, teacher: Teacher), Planned(Wednesday, 30, teacher: Teacher), Planned(Thursday, 55, teacher: Teacher),
            Planned(Wednesday, 90, teacher: Guid.CreateVersion7()),
        ]);

        Assert.Equal("iep.sessions.teacher_full", Code(days.RefusalOf(session, Wednesday, null)));
        Assert.Null(days.RefusalOf(session, Thursday, null));
    }

    [Fact]
    public void WithoutALength_NoDayIsFull()
    {
        PlanningDays days = Days(length: null, planned: [Planned(Wednesday, 900, Teacher, Student, Blue)]);

        Assert.Null(days.RefusalOf(session, Wednesday, Blue));
        Assert.Empty(days.FullRooms(session, Wednesday));
    }

    [Fact]
    public void ASessionThatStandsThere_CountsOnce()
    {
        DayMinutes own = new(session.SessionId, Wednesday, Teacher, Student, Blue, 45);

        Assert.Null(Days(planned: [own, Planned(Wednesday, 55, Teacher, Student, Blue)]).RefusalOf(session, Wednesday, Blue));
        Assert.Equal("iep.sessions.teacher_full", Code(Days(planned: [own, Planned(Wednesday, 56, Teacher)]).RefusalOf(session, Wednesday, Blue)));

        // With another teacher by now it is new to the day of that one.
        SessionToPlan handedOver = session with { TeacherId = Guid.CreateVersion7() };
        Assert.Equal(
            "iep.sessions.teacher_full", Code(Days(planned: [own, Planned(Wednesday, 56, handedOver.TeacherId)]).RefusalOf(handedOver, Wednesday, Blue)));
    }

    [Fact]
    public void ARoom_IsAnActiveOneOfTheBranch()
    {
        var other = Guid.CreateVersion7();
        Error? refusal = Days().RefusalOf(session, Wednesday, other);

        Assert.Equal(("iep.sessions.room_not_offered", other), (Code(refusal), refusal!.Extensions!["roomId"]));
    }

    [Fact]
    public void WhatASessionKeeps_IsNotAskedAboutAgain_HoweverFullTheDayIs()
    {
        var closed = Guid.CreateVersion7();
        PlanningDays days = Days(
            absences: [new TeacherAbsenceSummary(Teacher, Wednesday, Wednesday)],
            planned: [new DayMinutes(session.SessionId, Wednesday, Teacher, Student, closed, 45), Planned(Wednesday, 300, Teacher, Student, closed)]);
        SessionPlan stands = new(Wednesday, closed, SessionPriority.Normal);

        Assert.Null(days.RefusalOfMove(session, stands, stands));
        Assert.Null(days.RefusalOfMove(session, stands, stands with { Priority = SessionPriority.High }));
        Assert.Null(days.RefusalOfMove(session, stands, stands with { RoomId = null }));
        Assert.Null(days.RefusalOfMove(session, stands, stands with { RoomId = Red }));

        // Out of the full day it always goes, but not with the Room that is no longer offered.
        Assert.Null(days.RefusalOfMove(session, stands, new SessionPlan(Thursday, null, SessionPriority.Normal)));
        Assert.Equal("iep.sessions.room_not_offered", Code(days.RefusalOfMove(session, stands, stands with { Day = Thursday })));
    }

    [Fact]
    public void AnotherRoom_IsAskedAboutAlsoOnTheSameDay()
    {
        PlanningDays days = Days(planned: [new DayMinutes(session.SessionId, Wednesday, Teacher, Student, Blue, 45), Planned(Wednesday, 56, room: Red)]);
        SessionPlan stands = new(Wednesday, Blue, SessionPriority.Normal);

        Assert.Equal("iep.sessions.room_full", Code(days.RefusalOfMove(session, stands, stands with { RoomId = Red })));
    }

    [Fact]
    public void OnADayThatHasPassed_ItKeepsEverything_UnlessItGoesToALaterOne()
    {
        PlanningDays days = Days();
        SessionPlan stands = new(Monday, Blue, SessionPriority.Normal);

        Assert.Null(days.RefusalOfMove(session, stands, stands));
        Assert.Equal("iep.sessions.day_past", Code(days.RefusalOfMove(session, stands, stands with { Priority = SessionPriority.High })));
        Assert.Equal("iep.sessions.day_past", Code(days.RefusalOfMove(session, stands, stands with { RoomId = null })));
        Assert.Null(days.RefusalOfMove(session, stands, new SessionPlan(Wednesday, Red, SessionPriority.Low)));
    }

    private static string? Code(Error? refusal) => refusal?.Code;

    private static DayMinutes Planned(DateOnly day, int minutes, Guid? teacher = null, Guid? student = null, Guid? room = null) =>
        new(Guid.CreateVersion7(), day, teacher ?? Guid.CreateVersion7(), student ?? Guid.CreateVersion7(), room, minutes);

    private static PlanningDays Days(
        int? length = 100, DateOnly? dayOff = null, TeacherAbsenceSummary[]? absences = null, DayMinutes[]? planned = null) =>
        new(
            Tuesday,
            [
                .. Enumerable.Range(0, 5).Select(Monday.AddDays)
                    .Select(d => new BranchCalendarDay(d, d != Friday, d == dayOff ? "إجازة" : null, length)),
            ],
            absences ?? [], [new RoomSummary(Blue, "Blue"), new RoomSummary(Red, "Red")], planned ?? []);
}
