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
        Assert.Equal(("iep.sessions.day_off", "إجازة", "Day off"), (Code(off), off!.Extensions!["dayOffNameAr"], off.Extensions["dayOffNameEn"]));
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

    /// <summary>Of a session that keeps its day while somebody else comes to hold it: a Day off is no reason there, and a session that stands on the day already
    /// counts once.</summary>
    [Theory]
    [InlineData(55, false)]
    [InlineData(56, true)]
    public void OnTheDayThatItHas_OnlyWhoHoldsItAndItsRoomAreAsked(int planned, bool isTooLong)
    {
        PlanningDays ofTeacher = Days(dayOff: Wednesday, planned: [Planned(Wednesday, planned, teacher: Teacher)])
            .With([new DayMinutes(session.SessionId, Wednesday, Teacher, Student, Blue, 45)]);
        PlanningDays ofRoom = Days(planned: [Planned(Wednesday, planned, room: Blue)]);

        Assert.Equal(isTooLong ? "iep.sessions.teacher_full" : null, Code(ofTeacher.RefusalOfHolder(session, Wednesday)));
        Assert.Equal(isTooLong, ofTeacher.IsTooLong(session, Wednesday, null));
        Assert.Equal(isTooLong, ofRoom.IsTooLong(session, Wednesday, Blue));
        Assert.False(ofRoom.IsTooLong(session, Wednesday, null));
    }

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

    /// <summary>45 and 30 minutes together are 45 of the teacher and of the Room, and 55 more fill the day of 100.</summary>
    [Theory]
    [InlineData(55, null, null)]
    [InlineData(56, "iep.sessions.teacher_full", "iep.sessions.room_full")]
    public void AGroup_CountsOnce_WithItsLongestSession_ForTheTeacherAndTheRoom(int beside, string? teacher, string? room)
    {
        var group = Guid.CreateVersion7();
        DayMinutes longest = Planned(Wednesday, 45, Teacher, room: Blue, group: group);
        DayMinutes shorter = Planned(Wednesday, 30, Teacher, room: Blue, group: group);
        SessionToPlan next = session with { Minutes = beside };

        Assert.Equal(teacher, Code(Days(planned: [longest, shorter]).RefusalOf(next, Wednesday, null)));
        Assert.Equal(room, Code(Days(planned: [longest, shorter]).RefusalOf(next with { TeacherId = Guid.CreateVersion7() }, Wednesday, Blue)));
        Assert.Equal(75, DayMinutes.Of([longest, Planned(Wednesday, 30)]));
        Assert.Equal(45, DayMinutes.Of([longest, shorter]));
    }

    [Fact]
    public void ASessionOfAGroupThatStandsThere_CountsWithTheOthers_AndItsStudentByItself()
    {
        var group = Guid.CreateVersion7();
        DayMinutes own = new(session.SessionId, Wednesday, Teacher, Student, Blue, 45, group);
        DayMinutes other = Planned(Wednesday, 60, Teacher, room: Blue, group: group);
        SessionToPlan together = session with { Together = [other.SessionId] };

        // 60 for the two and 40 beside them.
        Assert.Null(Days(planned: [own, other, Planned(Wednesday, 40, Teacher, room: Blue)]).RefusalOf(together, Wednesday, Blue));
        Assert.Equal("iep.sessions.teacher_full", Code(Days(planned: [own, other, Planned(Wednesday, 41, Teacher)]).RefusalOf(together, Wednesday, Blue)));

        // The student is not in the session of the other one.
        Assert.Null(Days(planned: [own, other, Planned(Wednesday, 55, student: Student)]).RefusalOf(together, Wednesday, Blue));
        Assert.Equal("iep.sessions.student_full", Code(Days(planned: [own, other, Planned(Wednesday, 56, student: Student)]).RefusalOf(together, Wednesday, Blue)));
    }

    [Theory]
    [InlineData(40, null)]
    [InlineData(41, "iep.sessions.room_full")]
    public void AnotherRoom_HasToFitTheWholeGroup(int planned, string? code)
    {
        var group = Guid.CreateVersion7();
        DayMinutes own = new(session.SessionId, Wednesday, Teacher, Student, Blue, 45, group);
        DayMinutes other = Planned(Wednesday, 60, Teacher, room: Blue, group: group);
        PlanningDays days = Days(planned: [own, other, Planned(Wednesday, planned, room: Red)]);
        SessionToPlan together = session with { Together = [other.SessionId] };
        SessionPlan stands = new(Wednesday, Blue, SessionPriority.Normal);

        Assert.Equal(code, Code(days.RefusalOfMove(together, stands, stands with { RoomId = Red })));
        Assert.Equal(code is null ? [] : [Red], days.FullRooms(together, Wednesday));
    }

    [Fact]
    public void ComingToAGroup_IsRefusedOnlyByWhatItMakesLonger()
    {
        DayMinutes own = new(session.SessionId, Wednesday, Teacher, Student, null, 45);
        DayMinutes other = Planned(Wednesday, 30, Teacher, room: Blue);
        SessionToPlan coming = session with { Together = [other.SessionId] };
        SessionPlan stands = new(Wednesday, null, SessionPriority.Normal);

        // The day of the teacher gets shorter by it, however long it is, and an absence is not asked about again.
        PlanningDays days = Days(
            absences: [new TeacherAbsenceSummary(Teacher, Wednesday, Wednesday)], planned: [own, other, Planned(Wednesday, 300, Teacher)]);
        Assert.Null(days.RefusalOfJoining(coming, stands, Blue));

        // The Room has the longer of the two from then on: 45 instead of 30.
        Assert.Null(Days(planned: [own, other, Planned(Wednesday, 55, room: Blue)]).RefusalOfJoining(coming, stands, Blue));
        Assert.Equal("iep.sessions.room_full", Code(Days(planned: [own, other, Planned(Wednesday, 56, room: Blue)]).RefusalOfJoining(coming, stands, Blue)));
        Assert.Null(Days(planned: [own with { Minutes = 30 }, other, Planned(Wednesday, 300, room: Blue)])
            .RefusalOfJoining(coming with { Minutes = 30 }, stands, Blue));

        var closed = Guid.CreateVersion7();
        Assert.Equal("iep.sessions.room_not_offered", Code(days.RefusalOfJoining(coming, stands, closed)));
        Assert.Equal("iep.sessions.day_past", Code(days.RefusalOfJoining(coming, stands with { Day = Monday }, null)));
    }

    /// <summary>With 60 and 50 in one group, 30 beside it and a day of 100: when the 60 goes to the 30, the 50 stays behind, and that is 110.</summary>
    [Fact]
    public void GoingFromOneGroupToAnother_CanMakeTheDayTooLong()
    {
        var group = Guid.CreateVersion7();
        DayMinutes own = new(session.SessionId, Wednesday, Teacher, Student, null, 60, group);
        DayMinutes left = Planned(Wednesday, 50, Teacher, group: group);
        DayMinutes to = Planned(Wednesday, 30, Teacher);

        Assert.Equal("iep.sessions.teacher_full", Code(Days(planned: [own, left, to]).RefusalOfJoining(
            session with { Minutes = 60, Together = [to.SessionId] }, new SessionPlan(Wednesday, null, SessionPriority.Normal), null)));
    }

    private static string? Code(Error? refusal) => refusal?.Code;

    private static DayMinutes Planned(DateOnly day, int minutes, Guid? teacher = null, Guid? student = null, Guid? room = null, Guid? group = null) =>
        new(Guid.CreateVersion7(), day, teacher ?? Guid.CreateVersion7(), student ?? Guid.CreateVersion7(), room, minutes, group);

    private static PlanningDays Days(
        int? length = 100, DateOnly? dayOff = null, TeacherAbsenceSummary[]? absences = null, DayMinutes[]? planned = null) =>
        new(
            Tuesday,
            [
                .. Enumerable.Range(0, 5).Select(Monday.AddDays)
                    .Select(d => new BranchCalendarDay(d, d != Friday, d == dayOff ? "إجازة" : null, d == dayOff ? "Day off" : null, length) { DayOffId = d == dayOff ? Guid.NewGuid() : null }),
            ],
            absences ?? [], [new RoomSummary(Blue, "Blue"), new RoomSummary(Red, "Red")], planned ?? []);
}
