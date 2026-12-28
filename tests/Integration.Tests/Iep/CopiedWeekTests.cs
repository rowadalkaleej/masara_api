using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 94: the week before, copied into an empty one with the next sessions of each service.</summary>
public sealed class CopiedWeekTests(ApiFactory factory) : SessionGroupTestBase(factory)
{
    private const string NextWednesday = "2030-01-23";

    [Fact]
    public async Task ASupervisorCopiesTheWeek_WithItsDaysRoomsPrioritiesAndOrder_AndNoSessionOfItChanges()
    {
        using Planned p = await PlannedAsync();
        (Guid otherStudent, _, Guid other) = await CopyForAnotherStudentAsync(p.World, p.Iep, OthersIdNumber);
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue, "High");
        JsonElement second = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Thursday));
        JsonElement others = ItemOfEdit(await PlaceAsync(p.Huda, other, Thursday, priority: "Normal"));
        await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Thursday, SessionOf(others), SessionOf(second)));
        await ApproveWeekAsync(p.Huda);
        await ReadAsync(TryNotHeldAsync(p.Mohamed, (await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech))[0]));
        JsonElement before = await ScheduleAsync(p.Huda);
        await DrainOutboxAsync();
        string line = await LineOfAsync(p.Huda, p.Iep, p.Speech);
        int lines = (await HistoryAsync(p.Huda, p.Iep)).Length;

        JsonElement copied = await ReadAsync(TryCopyAsync(p.Huda, NextSunday));

        // Also the one that was Not held. The other student had one session only, so one is still to place.
        Assert.Equal((3, 1), PlacedIn(copied));
        JsonElement week = copied.GetProperty("week");
        Assert.Equal(("Draft", "ChooseDays"), (StateOfWeek(week), NextStepOf(week)));
        Assert.Equal(
            [(p.World.Student, 3, NextWednesday, "Blue", "High", 1), (otherStudent, 2, NextThursday, null, "Normal", 1), (p.World.Student, 4, NextThursday, null, "Normal", 2)],
            ItemsOfWeek(week).Select(i => (
                i.GetProperty("studentId").GetGuid(), NumberIn(i), Text(i, "day")!, RoomOf(i), Text(i, "priority")!, Number(i, "position") ?? 0)));
        Assert.All(ItemsOfWeek(week), i => Assert.Equal((true, p.MohamedId), (Is(i, "isDraft"), i.GetProperty("teacherId").GetGuid())));

        await DrainOutboxAsync();
        Assert.Equal(before.GetProperty("items").GetRawText(), (await ScheduleAsync(p.Huda)).GetProperty("items").GetRawText());
        Assert.Equal(line, await LineOfAsync(p.Huda, p.Iep, p.Speech));
        Assert.Equal(lines, (await HistoryAsync(p.Huda, p.Iep)).Length);
        Assert.Single(await ToldAsync(p.Mohamed, ApprovedKey));
        Assert.Empty(await ToldAsync(p.Mohamed, ChangedKey));

        // Only the approval puts it on the sessions.
        await ApproveWeekAsync(p.Huda, NextSunday);
        Assert.Equal($"{line[..line.IndexOf(" 3", StringComparison.Ordinal)]} 3@{NextWednesday} 4@{NextThursday}", await LineOfAsync(p.Huda, p.Iep, p.Speech));
    }

    [Fact]
    public async Task NoMoreIsCopiedThanTheServiceHasLeft_TheEarliestDaysFirst()
    {
        using Planned p = await PlannedAsync();
        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 6));
        foreach (string day in new[] { Thursday, Today, Wednesday })
        {
            await PlaceAsync(p.Huda, p.Service, day);
        }

        // Two a week, from a draft too. Its places hold the first three sessions.
        JsonElement copied = await ReadAsync(TryCopyAsync(p.Huda, NextSunday));
        Assert.Equal((2, 0), PlacedIn(copied));
        Assert.Equal($"4@2030-01-22* 5@{NextWednesday}*", LineOf(copied.GetProperty("week")));

        // One session has neither a day nor a place now, and then none.
        copied = await ReadAsync(TryCopyAsync(p.Huda, "2030-01-27"));
        Assert.Equal((1, 0), PlacedIn(copied));
        Assert.Equal("6@2030-01-29*", LineOf(copied.GetProperty("week")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NothingToCopy, TryCopyAsync(p.Huda, "2030-02-03"));
    }

    [Fact]
    public async Task APlaceThatAPlanningCheckRefuses_IsNotCopied_AndItsSessionIsStillToPlace()
    {
        using Planned p = await PlannedAsync();
        (_, _, Guid other) = await CopyForAnotherStudentAsync(p.World, p.Iep, OthersIdNumber);
        await PlaceAsync(p.Huda, p.Service, Today);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, other, Thursday);
        await PlaceAsync(p.Huda, other, Thursday);

        // Of the two on Thursday the second one finds the day full of the first.
        await SetLengthAsync(p.Huda, 60);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", "2030-01-22");
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, NextWednesday);

        JsonElement copied = await ReadAsync(TryCopyAsync(p.Huda, NextSunday));

        Assert.Equal((1, 3), PlacedIn(copied));
        Assert.Equal($"3@{NextThursday}*", LineOf(copied.GetProperty("week")));
        Assert.Equal([other, p.Service, p.Service], (await ToPlaceAsync(p.Huda, NextSunday)).Select(s => s.GetProperty("sessionServiceId").GetGuid()).OrderBy(s => s == p.Service));
    }

    [Fact]
    public async Task ACopyThatPlacesNothing_IsADraft_AndLeadsToChoosingDays()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, NextWednesday);

        JsonElement copied = await ReadAsync(TryCopyAsync(p.Huda, NextSunday));

        Assert.Equal((0, 2), PlacedIn(copied));
        Assert.Equal(("Draft", "ChooseDays"), (StateOfWeek(copied.GetProperty("week")), NextStepOf(copied.GetProperty("week"))));
    }

    [Fact]
    public async Task WhenTheRoomCannotBeUsed_TheSessionIsCopiedWithoutIt()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await PlaceAsync(p.Huda, p.Service, Thursday, await RoomAsync(p.Huda, "Red"));
        await SchoolWorld.DeactivateRoomAsync(p.Huda, Riyadh, blue);

        JsonElement week = (await ReadAsync(TryCopyAsync(p.Huda, NextSunday))).GetProperty("week");

        Assert.Equal([(3, NextWednesday, null), (4, NextThursday, "Red")], ItemsOfWeek(week).Select(i => (NumberIn(i), Text(i, "day")!, RoomOf(i))));
        Assert.Empty(ProblemsIn(week));
    }

    [Fact]
    public async Task ASubstituteOfTheWeekBefore_IsNotCopied()
    {
        using Planned p = await PlannedAsync();
        (HttpClient ramis, Guid ramiId, _) = await RamiAsync(p);
        using HttpClient rami = ramis;
        await ReadAsync(TrySubstituteAsync(p.Huda, (await SessionsOfAsync(p.Huda, p.Iep, p.Speech))[0], ramiId));
        Assert.Equal(ramiId, ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday)).GetProperty("teacherId").GetGuid());

        JsonElement week = (await ReadAsync(TryCopyAsync(p.Huda, NextSunday))).GetProperty("week");

        JsonElement item = Assert.Single(ItemsOfWeek(week));
        Assert.Equal((p.MohamedId, false, NextWednesday), (item.GetProperty("teacherId").GetGuid(), Is(item, "isSubstitute"), Text(item, "day")));
    }

    [Fact]
    public async Task AGroup_IsCopiedAsANewOne_ThatCountsOnce_AndIsNoneWhenOneOfTwoStaysBehind()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, _) = await GroupedAsync(g, Wednesday, await RoomAsync(g.Huda, "Blue"));

        // The two together take 45 minutes of Mohamed and of the Room.
        await SetLengthAsync(g.Huda, 45);
        JsonElement week = (await ReadAsync(TryCopyAsync(g.Huda, NextSunday))).GetProperty("week");
        Assert.Equal("2+2*", GroupsIn(week, g));
        Assert.All(ItemsOfWeek(week), i => Assert.Equal((NextWednesday, "Blue"), (Text(i, "day"), RoomOf(i))));
        Assert.NotEqual(GroupOf(salems), GroupOf(ItemsOfWeek(week)[0]));
        Assert.Equal("1+1*", await GroupsAsync(g));

        // The other student has no session left for the week after that.
        await ReadAsync(TryTotalAsync(g.Huda, g.Other.Iep, g.Other.Service, 2));
        week = (await ReadAsync(TryCopyAsync(g.Huda, "2030-01-27"))).GetProperty("week");
        Assert.Equal(("3@2030-01-30*", string.Empty), (LineOf(week), GroupsIn(week, g)));
    }

    [Fact]
    public async Task ADraftThatWasNeverApproved_GivesItsSessionsToTheCopy_OnceItsWeekIsOver()
    {
        using GroupWorld g = await GroupWorldAsync();
        JsonElement salems = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Wednesday));
        JsonElement others = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));
        await ReadAsync(TryJoinAsync(g.Huda, others, salems));
        MoveToDate(NextSunday, 8);
        using HttpClient huda = await LaterAsync("huda");

        JsonElement week = (await ReadAsync(TryCopyAsync(huda, NextSunday))).GetProperty("week");

        // They were never held, so they are the next ones again.
        Assert.Equal(($"1@{NextWednesday}* 1@{NextWednesday}*", "1+1*"), (LineOf(week), GroupsIn(week, g)));
        Assert.Equal((0, 2), await StoredAsync());
    }

    [Fact]
    public async Task OnlyAnEmptyWeekThatIsNotOver_IsCopiedInto()
    {
        using Planned p = await PlannedAsync();
        await AssertRefusedAsync(HttpStatusCode.Conflict, WeekOver, TryCopyAsync(p.Huda, "2030-01-08"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NothingToCopy, TryCopyAsync(p.Huda, Wednesday));
        await AssertInvalidAsync(TryCopyAsync(p.Huda, null), "week");
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotEmpty, TryCopyAsync(p.Huda, Wednesday));

        // A day from the IEP stands in the week too.
        await PlanAsync(p.Huda, p.Iep, p.Speech, (4, NextMonday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotEmpty, TryCopyAsync(p.Huda, NextSunday));
        await ReadAsync(TryPlanAsync(p.Huda, (await SessionsOfAsync(p.Huda, p.Iep, p.Speech))[3], null));
        await ApproveWeekAsync(p.Huda, NextSunday);
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotEmpty, TryCopyAsync(p.Huda, NextSunday));
        Assert.Equal(string.Empty, LineOf(await ScheduleAsync(p.Huda, NextSunday)));
    }
}
