using Education.Contracts;
using Iep.Application.Features.Ieps;
using Iep.Application.Features.Schedules;
using Iep.Contracts;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;

namespace Iep.UnitTests;

/// <summary>What stands in the way of what, when a whole week is planned at once. It is Tuesday 15 January 2030, the branch has school from Sunday to Thursday
/// for 60 minutes a day, and Mohamed holds the sessions.</summary>
public sealed class WeekPlannerTests
{
    private static readonly DateOnly Friday = new(2030, 1, 11);
    private static readonly DateOnly Tuesday = new(2030, 1, 15);
    private static readonly DateOnly Wednesday = new(2030, 1, 16);
    private static readonly DateOnly Thursday = new(2030, 1, 17);
    private static readonly DateOnly End = new(2030, 6, 30);

    private static readonly Guid Branch = Guid.CreateVersion7();
    private static readonly Guid Mohamed = Guid.CreateVersion7();
    private static readonly Guid Rami = Guid.CreateVersion7();
    private static readonly Guid Blue = Guid.CreateVersion7();
    private static readonly Guid Group = Guid.CreateVersion7();

    private int students;

    [Fact]
    public void AFill_BeginsWithWhatHasTheFewestDays()
    {
        ServiceToPlan any = Service(45);
        ServiceToPlan onlyToday = Service(45, lastDay: Tuesday);

        PlannedWeek filled = WeekPlanner.Fill(Week([any, onlyToday]));

        Assert.Equal((Tuesday, Wednesday), (DayOf(filled, onlyToday), DayOf(filled, any)));
    }

    [Fact]
    public void ThenItTakesTheLongest_SoThatTheShortOnesShareADay()
    {
        ServiceToPlan[] services = [Service(30), Service(30), Service(60)];

        PlannedWeek filled = WeekPlanner.Fill(Week(services, dayOff: Thursday));

        Assert.Equal([Wednesday, Wednesday, Tuesday], services.Select(s => DayOf(filled, s)));
    }

    [Fact]
    public void AServiceThatStartsInTheMiddleOfTheWeek_IsNeitherFilledNorCopiedBeforeThat()
    {
        ServiceToPlan late = Service(30, starts: Thursday);

        Assert.Equal(Thursday, DayOf(WeekPlanner.Fill(Week([late])), late));
        Assert.Null(Of(WeekPlanner.Copy(Week([late], previous: [Before(late, 1)])), late));
    }

    [Fact]
    public void AFill_TakesTheNextSessionOfAService_AndNoneAfterItWhenThatFindsNoDay()
    {
        ServiceToPlan service = Service(30, lastDay: Tuesday.AddDays(-1));

        PlannedWeek filled = WeekPlanner.Fill(Week([service]));

        Assert.Empty(filled.Sessions);
        Assert.Equal(2, filled.Services[service.Service.Id].Next!.Number);
    }

    [Fact]
    public void ACopiedGroupThatDoesNotFitItsRoom_StaysAGroup_AndHasNone()
    {
        ServiceToPlan beside = Service(15, teacher: Rami);
        (ServiceToPlan shorter, ServiceToPlan longer) = (Service(45), Service(60));

        PlannedWeek copied = WeekPlanner.Copy(Week(
            [beside, shorter, longer], previous: [Before(beside, 1), Before(shorter, 2, Group), Before(longer, 3, Group)]));

        // 15 and 45 minutes are the whole day of the Room, and 15 and 60 are more.
        ScheduledSession[] group = [Of(copied, shorter)!, Of(copied, longer)!];
        Assert.All(group, s => Assert.Equal((Wednesday, null), (s.Day, s.Plan.RoomId)));
        Assert.Equal(group[0].GroupId, group[1].GroupId);
        Assert.NotNull(group[0].GroupId);
        Assert.NotEqual(Group, group[0].GroupId);
        Assert.Equal(Blue, Of(copied, beside)!.Plan.RoomId);
    }

    [Fact]
    public void WhenOneOfAGroupCannotCome_TheOthersStayTogether_AndTheLastOneIsInNone()
    {
        ServiceToPlan[] services = [Service(45), Service(45, lastDay: Tuesday), Service(45)];
        ScheduledSession[] previous = [Before(services[0], 1, Group), Before(services[1], 2, Group), Before(services[2], 3, Group)];

        PlannedWeek copied = WeekPlanner.Copy(Week(services, previous: previous));
        Assert.Null(Of(copied, services[1]));
        Assert.Equal([Of(copied, services[2])!.Session.Id], Of(copied, services[0])!.Together);
        Assert.Equal(1, copied.LeftOf(copied.Services[services[1].Service.Id]));

        copied = WeekPlanner.Copy(Week(services[..2], previous: previous[..2]));
        Assert.Equal((Wednesday, Blue, null), (DayOf(copied, services[0]), Of(copied, services[0])!.Plan.RoomId, Of(copied, services[0])!.GroupId));
    }

    private static ScheduledSession? Of(PlannedWeek week, ServiceToPlan of) => week.Sessions.SingleOrDefault(s => s.Service.Id == of.Service.Id);

    private static DateOnly? DayOf(PlannedWeek week, ServiceToPlan of) => Of(week, of)?.Day;

    /// <summary>A group service once a week, with two sessions. Each is of another student, whose id is higher than those before.</summary>
    private ServiceToPlan Service(int minutes, Guid? teacher = null, DateOnly? lastDay = null, DateOnly? starts = null)
    {
        IepValue name = new(null, "محمد", "Mohamed");
        SessionServiceTerms terms = new(new PickedEntry(Guid.Empty, "SPEECH", "نطق", "Speech"), ServiceMode.Both, 1, minutes, IsGroup: true, starts, null);
        SessionService service = SessionService.Add(Guid.CreateVersion7(), terms, teacher ?? Mohamed, name, Mohamed, default).Service;
        ScheduledIep iep = new(service.IepId, new Guid(++students, 0, 0, new byte[8]), IepStatus.Active, lastDay ?? End);
        return new ServiceToPlan(service, iep, [Session.Of(service, 2), Session.Of(service, 3)], 2);
    }

    /// <summary>The first session of the service, on the Wednesday before in the blue Room.</summary>
    private static ScheduledSession Before(ServiceToPlan of, int order, Guid? group = null) =>
        new(Session.Of(of.Service, 1), of.Service, of.Iep, SchedulePlace.Of(
            Guid.CreateVersion7(), Branch, new SessionPlan(Wednesday.AddDays(-7), Blue, SessionPriority.Normal), order, Mohamed, default)) { GroupId = group };

    private static PlannedWeek Week(ServiceToPlan[] services, DateOnly? dayOff = null, ScheduledSession[]? previous = null)
    {
        BranchCalendarDay[] days =
        [
            .. Enumerable.Range(0, 7).Select(Friday.AddDays)
                .Select(d => new BranchCalendarDay(d, d.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday), d == dayOff ? "إجازة" : null, d == dayOff ? "Day off" : null, 60) { DayOffId = d == dayOff ? Guid.NewGuid() : null }),
        ];
        return new PlannedWeek(
            new BranchWeek(Branch, SchoolWeek.Of(days), Friday, Friday.AddDays(2), Thursday, days), Tuesday, null,
            services.Select(s => s.Iep.StudentId).ToHashSet(), [], services.ToDictionary(s => s.Service.Id),
            new PlanningDays(Tuesday, days, [], [new RoomSummary(Blue, "Blue")], []), previous ?? []);
    }
}
