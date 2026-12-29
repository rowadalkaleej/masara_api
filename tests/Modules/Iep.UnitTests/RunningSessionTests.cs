using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;

namespace Iep.UnitTests;

/// <summary>Until when a session runs, on which day it was held, and what two of them cannot share. It is Tuesday 15 January 2030, and a session takes 45
/// minutes.</summary>
public sealed class RunningSessionTests
{
    private static readonly DateTimeOffset Ten = new(2030, 1, 15, 10, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Monday = new(2030, 1, 14);
    private static readonly DateOnly Tuesday = new(2030, 1, 15);
    private static readonly DateOnly Wednesday = new(2030, 1, 16);
    private static readonly Guid Mohamed = Guid.CreateVersion7();

    [Fact]
    public void ItRuns_ForTwiceItsPlannedLength_AndNoLongerAtThatMoment()
    {
        Session session = Planned(null);
        Assert.Equal((false, false), StateAt(session, Ten));
        session.Start(Tuesday, Mohamed, Ten);

        Assert.Equal((true, false), StateAt(session, Ten));
        Assert.Equal((true, false), StateAt(session, Ten.AddMinutes(90).AddTicks(-1)));
        Assert.Equal((false, true), StateAt(session, Ten.AddMinutes(90)));
        Assert.Equal((false, true), StateAt(session, Ten.AddDays(3)));

        // Whatever it took so far, and once it was saved it is neither.
        Assert.True(session.StopRunning());
        Assert.Equal((false, false), StateAt(session, Ten));
        Assert.Equal((false, false), StateAt(session, Ten.AddDays(3)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2030-01-14")]
    [InlineData("2030-01-15")]
    [InlineData("2030-01-16")]
    public void Started_ItIsHeldToday_WhateverItsPlannedDate(string? planned)
    {
        DateOnly? day = planned is null ? null : DateOnly.ParseExact(planned, "yyyy-MM-dd", null);
        Session session = Planned(day);

        session.Start(Tuesday, Mohamed, Ten);

        Assert.Equal((SessionStatus.Draft, day, Tuesday, 45, Ten), (session.Status, session.PlannedDate, session.HeldDate, session.ActualMinutes, session.RunningSince));
    }

    [Fact]
    public void EnteredAsHeld_ItWasHeldOnItsPlannedDate_OrTodayWithoutOne_AndNeverRuns()
    {
        foreach ((DateOnly? planned, DateOnly held) in new (DateOnly?, DateOnly)[] { (Monday, Monday), (Tuesday, Tuesday), (null, Tuesday) })
        {
            Session session = Planned(planned);
            Assert.Null(session.EnterAsHeldRefusal(Tuesday));

            session.EnterAsHeld(Tuesday, Mohamed);

            Assert.Equal((SessionStatus.Draft, planned, held, 45), (session.Status, session.PlannedDate, session.HeldDate, session.ActualMinutes));
            Assert.Equal((false, false), StateAt(session, Ten));
        }

        Assert.Equal("iep.sessions.day_to_come", Planned(Wednesday).EnterAsHeldRefusal(Tuesday)!.Code);
    }

    [Fact]
    public void WhatIsBusy_IsNamedInOneOrder_AndNoRoomIsNeverBusy()
    {
        (Guid salem, Guid other, Guid rami, Guid blue) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        SessionUse wanted = Use(salem, Mohamed, blue);

        Assert.Empty(wanted.BusyWith([]));
        Assert.Empty(wanted.BusyWith([Use(other, rami, null)]));
        Assert.Empty((wanted with { RoomId = null }).BusyWith([Use(other, rami, null), Use(other, rami, blue)]));
        Assert.Equal([BusyPart.Room], Parts(wanted, Use(other, rami, blue)));
        Assert.Equal([BusyPart.Teacher], Parts(wanted, Use(other, Mohamed, null)));
        Assert.Equal([BusyPart.Student, BusyPart.Teacher, BusyPart.Room], Parts(wanted, Use(other, rami, blue), Use(other, Mohamed, null), Use(salem, rami, null)));
    }

    [Fact]
    public void TheSessionsOfOneGroup_AreNotInTheWayOfEachOther_AndAllOthersAre()
    {
        (Guid salem, Guid other, Guid blue, Guid group) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        SessionUse wanted = Use(salem, Mohamed, blue) with { GroupId = group };

        Assert.Empty(wanted.BusyWith([Use(other, Mohamed, blue) with { GroupId = group }]));
        Assert.Equal([BusyPart.Teacher, BusyPart.Room], Parts(wanted, Use(other, Mohamed, blue)));
        Assert.Equal([BusyPart.Teacher, BusyPart.Room], Parts(wanted, Use(other, Mohamed, blue) with { GroupId = Guid.CreateVersion7() }));
        Assert.Equal([BusyPart.Teacher, BusyPart.Room], Parts(wanted with { GroupId = null }, Use(other, Mohamed, blue)));
    }

    private static BusyPart[] Parts(SessionUse wanted, params SessionUse[] running) => [.. wanted.BusyWith(running).Select(b => b.Part)];

    private static SessionUse Use(Guid student, Guid teacher, Guid? room) => new(Guid.CreateVersion7(), student, teacher, room);

    private static (bool IsRunning, bool IsLeftOpenTooLong) StateAt(Session session, DateTimeOffset now)
    {
        // The query and the code say the same.
        Assert.Equal(session.IsRunning(now), Session.RunningAt(now).Compile()(session));
        return (session.IsRunning(now), session.IsLeftOpenTooLong(now));
    }

    private static Session Planned(DateOnly? day)
    {
        PickedEntry speech = new(Guid.CreateVersion7(), "SPEECH", "نطق", "Speech");
        SessionService service = SessionService.Add(
            Guid.CreateVersion7(), new SessionServiceTerms(speech, ServiceMode.Individual, 2, 45, IsGroup: false, null, null), Mohamed,
            new IepValue(null, "محمد", "Mohamed"), Mohamed, Ten).Service;
        var session = Session.Of(service, 1);
        session.PlanFor(new SessionPlan(day, null, SessionPriority.Normal), day is null ? null : 1, service, Tuesday);
        return session;
    }
}
