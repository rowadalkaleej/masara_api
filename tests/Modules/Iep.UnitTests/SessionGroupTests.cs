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
        session.PlanFor(new SessionPlan(Wednesday, Guid.CreateVersion7(), SessionPriority.High), 1, service);
        Assert.Equal(Group, session.GroupId);

        session.PlanFor(new SessionPlan(Thursday, null, SessionPriority.High), 1, service);
        Assert.Equal((null, true), (session.GroupId, session.LeavesAnyGroup));

        session = Grouped();
        session.PlanFor(new SessionPlan(null, null, SessionPriority.Normal), null, service);
        Assert.Null(session.GroupId);
    }

    [Fact]
    public void AnotherHolder_TakesItOut_AndTheSameOneDoesNot()
    {
        Session session = Grouped();
        session.SetSubstitute(null);
        Assert.Equal(Group, session.GroupId);
        session.SetSubstitute(Rami);
        Assert.Null(session.GroupId);

        // A substitute who becomes the provider goes on holding it.
        session.JoinGroup(Group);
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

    [Fact]
    public void OneThatWasNotHeld_DoesNotComeBack_WhenItIsSetBack()
    {
        Session session = Grouped();
        session.MarkNotHeld(NotHeldReason.StudentAbsent, null, Mohamed, Ten);
        Assert.Null(session.GroupId);
        session.SetBack(service, Tuesday);
        Assert.Null(session.GroupId);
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

    private Session Grouped()
    {
        var session = Session.Of(service, 1);
        session.PlanFor(new SessionPlan(Wednesday, null, SessionPriority.Normal), 1, service);
        session.JoinGroup(Group);
        return session;
    }
}
