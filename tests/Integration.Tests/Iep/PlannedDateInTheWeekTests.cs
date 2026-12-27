using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 93: a planned date that is set from the IEP is one of the same Class Schedule. It obeys the same checks, and in an approved week it
/// is a change of that week.</summary>
public sealed class PlannedDateInTheWeekTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task ADateFromTheIep_StandsInTheWeek_InForceAlsoWhileThatIsADraft()
    {
        using Planned p = await PlannedAsync();
        await PlanAsync(p.Huda, p.Iep, p.Speech, (2, Wednesday));

        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal(("None", $"2@{Wednesday}", "SPEECH:1"), (StateOfWeek(week), LineOf(week), LeftOf(StudentIn(week, p.World.Student))));

        // The next one to place is number 1, and what is in force changes at once, without a log or a message.
        Assert.Equal(1, NumberIn(ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday))));
        JsonElement moved = await ReadAsync(TryChangeAsync(p.Huda, ItemWith(week, 2), Thursday, priority: "High", version: Version(ItemWith(week, 2))));
        Assert.Equal(("Draft", false), (StateOfWeek(moved), Is(ItemOfEdit(moved), "isDraft")));
        Assert.Equal($"1 2@{Thursday} 3 4", await LineOfAsync(p.Mohamed, p.Iep, p.Speech));
        Assert.Equal([("plannedDate", Wednesday, Thursday)], ChangesOf((await HistoryAsync(p.Mohamed, p.Iep))[0]));
        await ReadAsync(TryTakeOutAsync(p.Huda, ItemWith(week, 2)));
        Assert.Equal("1 2 3 4", await LineOfAsync(p.Mohamed, p.Iep, p.Speech));

        await DrainOutboxAsync();
        Assert.Empty(await ChangesOfWeekAsync(p.Huda));
        Assert.Empty(await ToldAsync(p.Mohamed, ChangedKey));
    }

    [Fact]
    public async Task ADateFromTheIep_ObeysTheSameChecks()
    {
        using Planned p = await PlannedAsync();
        await SetLengthAsync(p.Huda, 60);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Thursday);
        JsonElement[] sessions = await SessionsOfAsync(p.Huda, p.Iep, p.Speech);
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        // The place of the draft takes its minutes too.
        await AssertRefusedAsync(TeacherFull, TryPlanAsync(p.Huda, sessions[1], Wednesday));
        await AssertRefusedAsync(TeacherAbsent, TryPlanAsync(p.Huda, sessions[1], Thursday));
        await ReadAsync(TryPlanAsync(p.Huda, sessions[1], Today));
        await AssertRefusedAsync(TeacherFull, TryPlaceAsync(p.Huda, p.Service, Today));

        // The day that it has is no change, also when the day is full by now.
        await SetLengthAsync(p.Huda, 30);
        await ReadAsync(TryPlanAsync(p.Huda, sessions[1], Today));
        await ReadAsync(TryPlanAsync(p.Huda, sessions[1], null));
    }

    [Fact]
    public async Task TheRoom_GoesAlongToTheNewDay_AndTheRefusalNamesItWhenItIsTheReason()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await ApproveWeekAsync(p.Huda);
        JsonElement session = (await SessionsOfAsync(p.Huda, p.Iep, p.Speech))[0];

        await ReadAsync(TryPlanAsync(p.Huda, session, Thursday));
        Assert.Equal(blue, Id(ItemWith(await ScheduleAsync(p.Huda), 1).GetProperty("room")));

        await SchoolWorld.DeactivateRoomAsync(p.Huda, Riyadh, blue);
        JsonElement refused = await ReadAsync(TryPlanAsync(p.Huda, session, Wednesday), HttpStatusCode.BadRequest);
        Assert.Equal((RoomNotOffered, blue), (Text(refused, "code"), refused.GetProperty("roomId").GetGuid()));

        // Without a day it has no Room any more, and then it goes anywhere.
        await ReadAsync(TryPlanAsync(p.Huda, session, null));
        await ReadAsync(TryPlanAsync(p.Huda, session, Wednesday));
        Assert.True(IsNull(ItemWith(await ScheduleAsync(p.Huda), 1), "room"));
    }

    [Fact]
    public async Task ADateFromTheIep_TakesThePlaceOutOfTheDraft_WhichIsAnotherVersion()
    {
        using Planned p = await PlannedAsync();
        uint? version = VersionOf(await PlaceAsync(p.Huda, p.Service, Wednesday));

        await PlanAsync(p.Layla, p.Iep, p.Speech, (1, NextMonday));

        Assert.Equal(string.Empty, LineOf(await ScheduleAsync(p.Huda)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveWeekAsync(p.Huda, Wednesday, version));
        await ApproveWeekAsync(p.Huda);
        Assert.Equal($"1@{NextMonday} 2 3 4", await LineOfAsync(p.Huda, p.Iep, p.Speech));
    }

    [Fact]
    public async Task IntoOutOfAndBetweenApprovedWeeks_ItIsAChangeOfEach()
    {
        using Planned p = await PlannedAsync();
        await ReadAsync(TryApproveWeekAsync(p.Huda, Wednesday));
        await ReadAsync(TryApproveWeekAsync(p.Huda, NextMonday));

        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, Wednesday), (1, Thursday), (1, NextMonday), (1, "2030-01-28"));

        Assert.Equal(
            [("Removed", Thursday, NextMonday), ("Changed", Wednesday, Thursday), ("Placed", null, Wednesday)],
            (await ChangesOfWeekAsync(p.Huda)).Select(DaysIn));
        Assert.Equal([("Removed", NextMonday, "2030-01-28"), ("Placed", Thursday, NextMonday)], (await ChangesOfWeekAsync(p.Huda, NextMonday)).Select(DaysIn));
        Assert.Empty(await ChangesOfWeekAsync(p.Huda, "2030-01-28"));

        await DrainOutboxAsync();
        Assert.Equal(
            [$"/iep/sessions?week={LastSunday}", $"/iep/sessions?week={NextSunday}"],
            (await ToldAsync(p.Mohamed, ChangedKey)).Select(n => Text(n, "link")!).Order(StringComparer.Ordinal));

        static (string?, string?, string?) DaysIn(JsonElement change) =>
            (Text(change, "kind"), Text(change.GetProperty("before"), "day"), Text(change.GetProperty("after"), "day"));
    }

    [Fact]
    public async Task ASessionThatCameFromAnotherBranch_KeepsItsDay_AndIsPlannedByTheNewOne()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await ApproveWeekAsync(p.Huda);
        await MoveBranchAsync(p.World);

        Assert.Equal(string.Empty, LineOf(await ScheduleAsync(p.Huda)));
        JsonElement item = Assert.Single(ItemsOfWeek(await ScheduleAsync(p.World.Omar, branch: Jeddah)));
        Assert.Equal((Wednesday, "Blue"), (Text(item, "day"), Text(item.GetProperty("room"), "name")));

        await AssertRefusedAsync(RoomNotOffered, TryChangeAsync(p.World.Omar, item, Thursday, blue, branch: Jeddah));
        await ReadAsync(TryChangeAsync(p.World.Omar, item, Thursday, branch: Jeddah));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, TryChangeAsync(p.Huda, item, Wednesday));

        // Riyadh logged nothing of it: the student is not theirs any more.
        Assert.Empty(await ChangesOfWeekAsync(p.Huda));
    }
}
