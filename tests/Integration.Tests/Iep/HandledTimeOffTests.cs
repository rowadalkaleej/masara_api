using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>That sessions need a decision because of a Day off or an absence is handled for every Supervisor who was told, once none of them does any more. Huda adds
/// the time off, and Reem and Noor are told.</summary>
public sealed class HandledTimeOffTests(ApiFactory factory) : ReschedulingTestBase(factory)
{
    private static readonly string[] BothKeys = [DayOffKey, AbsenceKey];

    /// <summary>Both the Day off and the absence are on the day of the one session.</summary>
    [Theory]
    [InlineData("moved")]
    [InlineData("taken off its day")]
    [InlineData("not held")]
    [InlineData("the IEP ended")]
    [InlineData("the student left the branch")]
    [InlineData("the day has passed")]
    public async Task OnceTheLastSessionNeedsNoDecision_BothAreHandled_ForEverySupervisorWhoWasTold(string how)
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient noor = await StaffAsync(p.World.Ahmed, "noor", Supervisor, Riyadh);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        await DrainOutboxAsync();
        await RunHandledAsync();
        await AssertBothAsync(reem, noor, waiting: 1, handled: 0);

        JsonElement session = await NumberedAsync(p, 1);
        switch (how)
        {
            case "moved":
                await ReadAsync(TryPlanAsync(p.Huda, session, NextMonday));
                break;
            case "taken off its day":
                await ReadAsync(TryPlanAsync(p.Huda, session, null));
                break;
            case "not held":
                await ReadAsync(TryNotHeldAsync(p.Huda, session, "StaffAbsent"));
                break;
            case "the IEP ended":
                await ReadAsync(TryCancelIepAsync(p.Huda, p.Iep));
                break;
            case "the student left the branch":
                await MoveBranchAsync(p.World);
                break;
            default:
                MoveToDate(Thursday, 7);
                break;
        }

        await RunHandledAsync();

        using HttpClient reemLater = await LaterAsync("reem");
        using HttpClient noorLater = await LaterAsync("noor");
        await AssertBothAsync(reemLater, noorLater, waiting: 0, handled: 1);

        static async Task AssertBothAsync(HttpClient first, HttpClient second, int waiting, int handled)
        {
            foreach (string key in BothKeys)
            {
                await AssertWaitingAsync(first, key, waiting, handled);
                await AssertWaitingAsync(second, key, waiting, handled);
            }
        }
    }

    /// <summary>The session still needs a decision because of the other one.</summary>
    [Fact]
    public async Task TimeOffThatIsRemoved_IsHandled_AndTheOtherOneOnTheSameDayIsNot()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        Guid absence = await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        await DrainOutboxAsync();

        await SendAsync(p.Huda, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{absence}", null, HttpStatusCode.NoContent);
        await RunHandledAsync();
        await AssertWaitingAsync(reem, AbsenceKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(reem, DayOffKey, waiting: 1, handled: 0);

        await SendAsync(p.Huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{dayOff}", null, HttpStatusCode.NoContent);
        await RunHandledAsync();
        await AssertWaitingAsync(reem, DayOffKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task WhileOneOfTheSessionsStillWaits_ItIsHandledForNobody_AndASubstituteForTheLastOneHandlesIt()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday, Thursday);
        await DrainOutboxAsync();

        await ReadAsync(TrySubstituteAsync(p.Huda, await NumberedAsync(p, 1), rami.Id));
        await RunHandledAsync();
        await AssertWaitingAsync(reem, AbsenceKey, waiting: 1, handled: 0);

        await ReadAsync(TrySubstituteAsync(p.Huda, await NumberedAsync(p, 2), rami.Id));
        await RunHandledAsync();
        await AssertWaitingAsync(reem, AbsenceKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task AnotherDayOff_OfTheSameBranchOrOfAnotherOne_StaysAsItIs()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient salma = await StaffAsync(p.World.Ahmed, "salma", Supervisor, Jeddah);
        (Guid other, _, _) = await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await Factory.ExecuteAsync("update students.students set \"BranchId\" = @jeddah where \"Id\" = @student", ("jeddah", Jeddah), ("student", other));
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "الأول", Wednesday);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "الثاني", Thursday);
        await SchoolWorld.AddDayOffAsync(salma, Jeddah, "إجازة جدة", Wednesday);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, DayOffKey, waiting: 2, handled: 0);

        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 1), NextMonday));
        await RunHandledAsync();

        await AssertWaitingAsync(reem, DayOffKey, waiting: 1, handled: 1);
        Assert.Contains("الثاني", Text(Assert.Single(await ToldAsync(reem, DayOffKey), n => IsNull(n, "handledAt")), "bodyAr"), StringComparison.Ordinal);
        await AssertWaitingAsync(p.World.Omar, DayOffKey, waiting: 1, handled: 0);
    }

    /// <summary>Somebody gives a session its day while the job looks, and has the lock of the branch.</summary>
    [Fact]
    public async Task ASessionThatGetsTheDayAtOnce_KeepsItWaiting()
    {
        using Planned p = await PlannedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await ApproveWeekAsync(p.Huda);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        await DrainOutboxAsync();
        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 1), null));
        await DrainOutboxAsync();

        await AfterAnotherChangeInTheBranchAsync(
            "update iep.iep_sessions set \"PlannedDate\" = date '2030-01-16' where \"SessionServiceId\" = @service and \"Number\" = 2",
            async () =>
            {
                await RunHandledAsync();
                return new HttpResponseMessage(HttpStatusCode.OK);
            },
            ("service", p.Service));

        await AssertWaitingAsync(reem, DayOffKey, waiting: 1, handled: 0);
    }

    private Task RunHandledAsync() => RunJobAsync("iep.time-off-handled");
}
