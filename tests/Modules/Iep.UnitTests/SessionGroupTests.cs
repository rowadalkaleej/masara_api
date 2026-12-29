using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;

namespace Iep.UnitTests;

/// <summary>What takes a session out of its group, and what does not. It is Tuesday 15 January 2030, and Mohamed holds it on Wednesday.</summary>
public sealed class SessionGroupTests
{
    private static readonly DateTimeOffset Ten = new(2030, 1, 15, 10, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Tuesday = new(2030, 1, 15);
    private static readonly DateOnly Wednesday = new(2030, 1, 16);
    private static readonly DateOnly Thursday = new(2030, 1, 17);
    private static readonly Guid Mohamed = Guid.CreateVersion7();
    private static readonly Guid Rami = Guid.CreateVersion7();
    private static readonly Guid Group = Guid.CreateVersion7();
    private static readonly IepValue Name = new(null, "محمد", "Mohamed");

    private readonly SessionService service = Service(isGroup: true);

    [Fact]
    public void AnotherRoomOrPriority_KeepsItInTheGroup_AndAnotherDayOrNoneDoesNot()
    {
        Session session = Grouped();
        session.PlanFor(new SessionPlan(Wednesday, Guid.CreateVersion7(), SessionPriority.High), 1, service, Tuesday);
        Assert.Equal(Group, session.GroupId);

        session.PlanFor(new SessionPlan(Thursday, null, SessionPriority.High), 1, service, Tuesday);
        Assert.Equal((null, true), (session.GroupId, session.LeavesAnyGroup));

        session = Grouped();
        session.PlanFor(new SessionPlan(null, null, SessionPriority.Normal), null, service, Tuesday);
        Assert.Null(session.GroupId);
    }

    [Fact]
    public void AnotherHolder_TakesItOut_AndTheSameOneDoesNot()
    {
        Session session = Grouped();
        session.SetSubstitute(null, Tuesday);
        Assert.Equal(Group, session.GroupId);
        session.SetSubstitute(Rami, Tuesday);
        Assert.Null(session.GroupId);

        // A substitute who becomes the provider goes on holding it.
        session.JoinGroup(Group, Tuesday);
        service.GiveTo(Rami, Name, Name);
        session.Follow(service, 1, Tuesday);
        Assert.Equal((Rami, null, Group), (session.ProviderId, session.SubstituteId, session.GroupId));

        service.GiveTo(Mohamed, Name, Name);
        session.Follow(service, 1, Tuesday);
        Assert.Null(session.GroupId);
    }

    [Fact]
    public void AServiceThatIsNoGroupAnyMore_TakesItOut_AndAnotherLengthDoesNot()
    {
        Session session = Grouped();
        service.Change(Terms(isGroup: true, minutes: 30), Name);
        session.Follow(service, 1, Tuesday);
        Assert.Equal((30, Group), (session.Minutes, session.GroupId));

        service.Change(Terms(isGroup: false, minutes: 30), Name);
        session.Follow(service, 1, Tuesday);
        Assert.Null(session.GroupId);
    }

    /// <summary>Its day is Wednesday.</summary>
    [Theory]
    [InlineData("a substitute")]
    [InlineData("another provider")]
    [InlineData("a service that is no group any more")]
    public void OnItsDay_ItKeepsWhichGroupItLeft_AndBeforeThatItDoesNot(string how)
    {
        foreach ((DateOnly today, Guid? kept) in new[] { (Tuesday, (Guid?)null), (Wednesday, Group), (Thursday, Group) })
        {
            SessionService its = Service(isGroup: true);
            Session session = Grouped(its);
            Leave(session, its, today);

            // One whose day has passed stays with the provider that it had, and so in its group.
            bool stays = how == "another provider" && today == Thursday;
            Assert.Equal(stays ? null : kept, session.FormerGroupId);
            Assert.Equal((stays, false), (session.GroupId == Group, session.ReturnsToGroup));
            session.LeaveGroup(today);
            Assert.Equal((kept, kept is null ? null : Wednesday), (session.FormerGroupId, session.FormerGroupDay));
        }

        void Leave(Session session, SessionService its, DateOnly today)
        {
            switch (how)
            {
                case "a substitute":
                    session.SetSubstitute(Rami, today);
                    break;
                case "another provider":
                    its.GiveTo(Rami, Name, Name);
                    session.Follow(its, 1, today);
                    break;
                default:
                    its.Change(Terms(isGroup: false), Name);
                    session.Follow(its, 1, today);
                    break;
            }
        }
    }

    /// <summary>The group is of Wednesday, and it is Thursday.</summary>
    [Fact]
    public void ADayThatIsTakenOff_CountsAgain_OnceItWasHeldOnThatDayAfterAll()
    {
        Session session = Grouped();
        session.PlanFor(new SessionPlan(null, null, SessionPriority.Normal), null, service, Thursday);
        Assert.Equal((null, Group, Wednesday), (session.GroupId, session.FormerGroupId, session.FormerGroupDay));
        Assert.Empty(session.GroupsOfItsDay());

        session.EnterAsHeld(Thursday, Mohamed);
        Assert.False(session.WasHeldInGroup);
        Assert.False(session.CountsAsHeldWith([Grouped()]));
        session.Take(HeldOn(Wednesday));
        Assert.True(session.CountsAsHeldWith([Grouped()]));
    }

    [Fact]
    public void OneThatWasMoved_AndHeldOnItsNewDay_WasNotInTheGroup()
    {
        Session session = Grouped();
        session.PlanFor(new SessionPlan(Thursday, null, SessionPriority.Normal), 1, service, Thursday);
        session.EnterAsHeld(Thursday, Mohamed);
        Assert.False(session.CountsAsHeldWith([Grouped()]));

        // A group of the new day stands beside the one of the old day.
        session = Grouped();
        session.PlanFor(new SessionPlan(Thursday, null, SessionPriority.Normal), 1, service, Thursday);
        var another = Guid.CreateVersion7();
        session.JoinGroup(another, Thursday);
        Assert.Equal([another], session.GroupsOfItsDay());
        session.EnterAsHeld(Thursday, Mohamed);
        session.Take(HeldOn(Wednesday));
        Assert.Equal([another, Group], session.GroupsOfItsDay());
    }

    [Fact]
    public void AnotherDayBeforeItsDay_MakesItForget()
    {
        Session session = Grouped();
        session.PlanFor(new SessionPlan(Thursday, null, SessionPriority.Normal), 1, service, Tuesday);
        Assert.Equal((null, null), (session.FormerGroupId, session.FormerGroupDay));
    }

    /// <summary>It is Tuesday, and the group is of Wednesday.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NotHeldBeforeItsDay_ItKeepsItsGroup_AlsoAfterAStartThatWasUndone(bool wasStarted)
    {
        Session session = Grouped();
        if (wasStarted)
        {
            session.Start(Tuesday, Mohamed, Ten);
            session.UndoStart(service, Tuesday);
        }

        session.MarkNotHeld(NotHeldReason.StudentAbsent, null, Mohamed, Ten, Tuesday);
        session.SetBack(service, wasStarted ? Tuesday : Wednesday);

        Assert.Equal((Group, Wednesday, true), (session.FormerGroupId, session.FormerGroupDay, session.ReturnsToGroup));
        Assert.True(session.WasTogetherWith(Grouped()));

        // Somebody else holds it now, and its day is still to come.
        session.SetSubstitute(Rami, Tuesday);
        Assert.Equal((null, null, false), (session.FormerGroupId, session.FormerGroupDay, session.ReturnsToGroup));
    }

    /// <summary>A date of the IEP moved: no session with a day goes. An edit of the service itself takes one with a day, and never the one of a group whose day has
    /// come. It is Wednesday.</summary>
    [Fact]
    public void EachOfTheTwoRules_KeepsItsOwnSessions()
    {
        Session inGroup = Grouped();
        var dated = Session.Of(service, 2);
        dated.PlanFor(new SessionPlan(Thursday, null, SessionPriority.Normal), 1, service, Wednesday);
        var undated = Session.Of(service, 3);
        Session[] all = [inGroup, dated, undated];

        SessionSet byADate = new(service, all, 0, new HashSet<Guid>(), Wednesday, keepsDays: true);
        Assert.Equal([undated], byADate.Removed);
        SessionSet byTheService = new(service, all, 0, new HashSet<Guid>(), Wednesday, keepsDays: false);
        Assert.Equal([undated, dated], byTheService.Removed);
        Assert.Equal((1, 1), (byADate.Fixed, byTheService.Fixed));
    }

    /// <summary>What a Supervisor decides on one that needs rescheduling: another day, and somebody else who holds it then.</summary>
    [Fact]
    public void AnotherDayWithAnotherPerson_KeepsTheGroupOfTheOldDay()
    {
        Session session = Grouped();
        session.DoubtHolder(Ten);
        session.PlanFor(new SessionPlan(Thursday, null, SessionPriority.Normal), 1, service, Wednesday);
        session.SetSubstitute(Rami, Wednesday);

        Assert.Equal((Rami, null, null), (session.HolderId, session.GroupId, session.HolderInDoubtSince));
        Assert.Equal((Group, Wednesday), (session.FormerGroupId, session.FormerGroupDay));
        Assert.Empty(session.GroupsOfItsDay());
        session.EnterAsHeld(Thursday, Rami);
        session.Take(HeldOn(Wednesday));
        Assert.True(session.CountsAsHeldWith([Grouped()]));
    }

    [Fact]
    public void OneThatIsHandedBackToItsProvider_IsNotInTheGroupByItself_AndCanHaveBeenThere()
    {
        Session session = Grouped();
        session.SetSubstitute(Rami, Wednesday);
        session.DoubtHolder(Ten);
        session.SetSubstitute(null, Wednesday);

        Assert.Equal((Mohamed, null, null), (session.HolderId, session.GroupId, session.HolderInDoubtSince));
        Assert.Equal((Group, false), (session.FormerGroupId, session.ReturnsToGroup));
        Assert.True(session.WasTogetherWith(Grouped()));
    }

    /// <summary>A move of branch takes the Room, and says nothing about who was there.</summary>
    [Fact]
    public void WithoutItsRoom_ItIsStillInItsGroup()
    {
        Session session = Grouped();
        session.LeaveRoom();
        Assert.Equal(Group, session.GroupId);
        session.LeaveGroup(Wednesday);
        session.LeaveRoom();
        Assert.Equal([Group], session.GroupsOfItsDay());
    }

    [Fact]
    public void WhoIsMovedToAnotherGroupOnTheDay_WasNotInTheFirst()
    {
        Session session = Grouped();
        session.LeaveGroup(Wednesday);
        Assert.True(session.WasTogetherWith(Grouped()));
        session.JoinGroup(Guid.CreateVersion7(), Wednesday);
        Assert.False(session.WasTogetherWith(Grouped()));
    }

    /// <summary>Of three sessions one is enough. It is Wednesday.</summary>
    [Fact]
    public void FewerSessions_NeverRemoveOneOfAGroup_WhoseDayHasCome()
    {
        Session inGroup = Grouped();
        Session left = Grouped();
        left.SetSubstitute(Rami, Wednesday);
        var alone = Session.Of(service, 3);
        alone.PlanFor(new SessionPlan(Wednesday, null, SessionPriority.Normal), 1, service, Wednesday);

        SessionSet onTheDay = new(service, [inGroup, left, alone], 1, new HashSet<Guid>(), Wednesday, keepsDays: false);
        Assert.Equal([alone], onTheDay.Removed);
        Assert.Equal((2, 2), (onTheDay.Fixed, onTheDay.CountAfter));

        // The day before, nobody can have been there.
        SessionSet before = new(service, [inGroup, alone], 1, new HashSet<Guid>(), Tuesday, keepsDays: false);
        Assert.Single(before.Removed);
        Assert.Equal(0, before.Fixed);
    }

    [Fact]
    public void SetBack_ItIsStillOut_AndTakesTheRoomOfTheGroupWhenItReturns()
    {
        var blue = Guid.CreateVersion7();
        Session session = Grouped();
        session.MarkNotHeld(NotHeldReason.StudentAbsent, null, Mohamed, Ten, Wednesday);
        session.SetBack(service, Wednesday);
        Assert.Equal((null, Group, true), (session.GroupId, session.FormerGroupId, session.ReturnsToGroup));
        session.ReturnToGroup(Group, blue);
        Assert.Equal((Group, null, false, blue), (session.GroupId, session.FormerGroupId, session.ReturnsToGroup, session.RoomId));

        // One that was held meanwhile keeps the Room that it was in.
        session = Grouped();
        session.LeaveGroup(Wednesday, returns: true);
        session.Start(Wednesday, Mohamed, Ten);
        session.ReturnToGroup(Group, blue);
        Assert.Equal((Group, null), (session.GroupId, session.RoomId));
    }

    /// <summary>Only a person who says that all the others did not come proves that it was alone.</summary>
    [Fact]
    public void ItCountsAsHeldInAGroup_UnlessEveryOtherOneWasMarkedAsNotHeldByAPerson()
    {
        Session held = Grouped();
        held.EnterAsHeld(Wednesday, Mohamed);
        Session absent = Grouped();
        absent.MarkNotHeld(NotHeldReason.StudentAbsent, null, Mohamed, Ten, Wednesday);
        Session planned = Grouped();
        Session left = Grouped();
        left.SetSubstitute(Rami, Wednesday);
        Session moved = Grouped();
        moved.PlanFor(new SessionPlan(Thursday, null, SessionPriority.Normal), 1, service, Tuesday);

        Assert.False(held.CountsAsHeldWith([]));
        Assert.False(held.CountsAsHeldWith([absent, moved]));
        Assert.True(held.CountsAsHeldWith([absent, planned]));
        Assert.True(held.CountsAsHeldWith([left]));
        absent.SetBack(service, Wednesday);
        Assert.True(held.CountsAsHeldWith([absent]));
    }

    [Fact]
    public void OneThatWasStarted_StaysInTheGroup_AlsoWhenThatIsUndone_WhileItsHolderIsTheSame()
    {
        Session session = Grouped();
        session.Start(Tuesday, Mohamed, Ten);
        session.StopRunning();
        Assert.Equal(Group, session.GroupId);
        session.UndoStart(service, Tuesday);
        Assert.Equal((SessionStatus.Planned, Group), (session.Status, session.GroupId));

        session.Start(Tuesday, Mohamed, Ten);
        service.GiveTo(Rami, Name, Name);
        session.UndoStart(service, Tuesday);
        Assert.Equal((Rami, null), (session.HolderId, session.GroupId));

        session = Grouped();
        session.EnterAsHeld(Wednesday, Mohamed);
        Assert.Equal(Group, session.GroupId);
    }

    [Fact]
    public void APlace_LeavesItsGroup_WithAnotherDay_AndWhenItIsPutAnew()
    {
        var branch = Guid.CreateVersion7();
        SessionPlan plan = new(Wednesday, null, SessionPriority.Normal);
        var place = SchedulePlace.Of(Guid.CreateVersion7(), branch, plan, 1, Mohamed, Ten);
        place.JoinGroup(Group);
        place.Put(plan with { RoomId = Guid.CreateVersion7() }, 2);
        Assert.Equal(Group, place.GroupId);
        place.Put(plan with { Day = Thursday }, 1);
        Assert.Null(place.GroupId);

        place.JoinGroup(Group);
        place.PutAnew(branch, plan with { Day = Thursday }, 1, Mohamed, Ten);
        Assert.Null(place.GroupId);
    }

    private static SessionServiceTerms Terms(bool isGroup, int minutes = 45) =>
        new(new PickedEntry(Guid.Empty, "SPEECH", "نطق", "Speech"), ServiceMode.Both, 2, minutes, isGroup, null, null);

    private static SessionService Service(bool isGroup) => SessionService.Add(Guid.CreateVersion7(), Terms(isGroup), Mohamed, Name, Mohamed, Ten).Service;

    private static RecordEdit HeldOn(DateOnly day) => new(new SessionDetails(day, 45, null, null), [], []);

    private Session Grouped() => Grouped(service);

    private static Session Grouped(SessionService service)
    {
        var session = Session.Of(service, 1);
        session.PlanFor(new SessionPlan(Wednesday, null, SessionPriority.Normal), 1, service, Tuesday);
        session.JoinGroup(Group, Tuesday);
        return session;
    }
}
