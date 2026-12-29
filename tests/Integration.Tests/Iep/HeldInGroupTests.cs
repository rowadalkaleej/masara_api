using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Erasure;
using Students.Contracts.Erasure;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 90: when a session counts as held in a group, so that no guardian is shown its files. A group is known by its day, and what nobody can
/// tell counts as held together. Salem and another student are in the group, and it is Tuesday.</summary>
public sealed class HeldInGroupTests(ApiFactory factory) : SessionGroupTestBase(factory)
{
    private static async Task<bool> IsSharedAsync(HttpClient supervisor, JsonElement session) =>
        Is(await ReadSessionAsync(supervisor, session), "areFilesOfGroup");

    private static Task<(JsonElement Salems, JsonElement Others)> SessionsAsync(GroupWorld g, (JsonElement Salems, JsonElement Others) items) =>
        SessionsAsync(g.Huda, items);

    private static async Task<(JsonElement Salems, JsonElement Others)> SessionsAsync(HttpClient client, (JsonElement Salems, JsonElement Others) items) =>
        (await SessionOfItemAsync(client, items.Salems), await SessionOfItemAsync(client, items.Others));

    /// <summary>Salem's session is out of the group, and nothing says that he was not there.</summary>
    [Theory]
    [InlineData("another branch")]
    [InlineData("the end of the IEP")]
    [InlineData("a substitute")]
    [InlineData("another provider")]
    [InlineData("taken out of the group")]
    public async Task WhoeverLeftOnTheDay_BeforeAnythingWasRecorded_CanHaveBeenThere(string how)
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Today);
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, items);
        switch (how)
        {
            case "another branch":
                await MoveBranchAsync(g.P.World);
                await DeliverMoveAsync(g.Salem);
                break;
            case "the end of the IEP":
                await ReadAsync(TryCancelIepAsync(g.Huda, g.P.Iep));
                break;
            case "a substitute":
                await ReadAsync(TrySubstituteAsync(g.Huda, salems, ramiId));
                break;
            case "another provider":
                await ReadAsync(TryPutAsync(g.Huda, g.P.Iep, UrlOf(g.P.Speech, "/provider"), new { providerId = ramiId }));
                break;
            default:
                await ReadAsync(TryLeaveAsync(g.Huda, items.Salems));
                break;
        }

        Assert.Equal((0, 0), await StoredAsync());

        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));

        Assert.True(await IsSharedAsync(g.Huda, others));

        // The reopening gives the session back, and who records it later was there as well.
        if (how == "the end of the IEP")
        {
            await ReadAsync(TryReopenAsync(g.Huda, g.P.Iep, End));
        }

        HttpClient supervisor = how == "another branch" ? g.P.World.Omar : g.Huda;
        await ReadAsync(TryEnterAsHeldAsync(supervisor, salems));
        Assert.True(await IsSharedAsync(supervisor, salems));
    }

    [Fact]
    public async Task BothEnteredLate_AfterTheServiceBecameIndividual_WereHeldTogether()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Today));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryPutAsync(huda, g.P.Iep, UrlOf(g.P.Speech), Session(Id(g.P.Speech.GetProperty("service")), null, "Individual", 2, 45)));
        Assert.Equal((0, 0), await StoredAsync());

        foreach (JsonElement session in new[] { salems, others })
        {
            await ReadAsync(TryEnterAsHeldAsync(huda, session));
            Assert.True(await IsSharedAsync(huda, session));
        }
    }

    /// <summary>The proof can come after the start, and goes with it. The signature ends that.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhoWasAloneAfterAll_LosesTheMark_UntilTheSignature(bool isSigned)
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Today));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, salems));
        if (isSigned)
        {
            await ReadAsync(TrySignSessionAsync(g.Mohamed, others, Record(), finishLater: true));
        }

        // That he was started by mistake does not say that he was not there.
        await ReadAsync(TryUndoAsync(g.Mohamed, salems));
        Assert.True(await IsSharedAsync(g.Huda, others));

        await ReadAsync(TryNotHeldAsync(g.Mohamed, salems));

        Assert.Equal(isSigned, await IsSharedAsync(g.Huda, others));

        // Set back, he can have been there again.
        await ReadAsync(TrySetBackAsync(g.Mohamed, salems));
        Assert.True(await IsSharedAsync(g.Huda, others));
    }

    [Fact]
    public async Task AStartThatIsUndoneAndDoneAgain_CountsAnew()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Today));
        await ReadAsync(TryStartAsync(g.Mohamed, others));
        await ReadAsync(TryUndoAsync(g.Mohamed, others));
        await MoveBranchAsync(g.P.World);
        await DeliverMoveAsync(g.Salem);

        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));
        Assert.True(await IsSharedAsync(g.Huda, others));

        // A Supervisor of the other branch says that he was absent.
        await ReadAsync(TryUndoAsync(g.Mohamed, others));
        await ReadAsync(TryNotHeldAsync(g.P.World.Omar, salems));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));
        Assert.False(await IsSharedAsync(g.Huda, others));
    }

    [Fact]
    public async Task OfThree_TheOnesWhoCameWereTogether_AndOnlyTheLastOneWasAlone()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Today);
        JsonElement third = ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Today));
        await ReadAsync(TryJoinAsync(g.Huda, third, items.Others));
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, items);
        third = await SessionOfItemAsync(g.Huda, third);

        await ReadAsync(TryNotHeldAsync(g.Mohamed, salems));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, third));
        Assert.True(await IsSharedAsync(g.Huda, others));
        Assert.True(await IsSharedAsync(g.Huda, third));

        await ReadAsync(TryUndoAsync(g.Mohamed, third));
        Assert.True(await IsSharedAsync(g.Huda, others));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, third));
        Assert.False(await IsSharedAsync(g.Huda, others));
    }

    /// <summary>The group is of Tuesday. On Wednesday Salem's day is taken off, and the other one gets another day.</summary>
    [Fact]
    public async Task ADayThatWasTakenOff_CountsOnceTheSessionWasHeldOnItAfterAll_AndAMovedOneDoesNot()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Today);
        JsonElement third = ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Today));
        await ReadAsync(TryJoinAsync(g.Huda, third, items.Others));
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, items);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryPlanAsync(huda, salems, null));
        await ReadAsync(TryPlanAsync(huda, others, Wednesday));

        await ReadAsync(TryEnterAsHeldAsync(huda, others));
        Assert.False(await IsSharedAsync(huda, others));

        // Without a day it is entered for today, and the teacher says then when it really was.
        await ReadAsync(TryEnterAsHeldAsync(huda, salems));
        Assert.False(await IsSharedAsync(huda, salems));
        await ReadAsync(TryRecordAsync(huda, salems, RecordOf(Today, 45, null, null)));
        Assert.True(await IsSharedAsync(huda, salems));
        await ReadAsync(TryRecordAsync(huda, salems, RecordOf(Wednesday, 45, null, null)));
        Assert.False(await IsSharedAsync(huda, salems));
    }

    /// <summary>He is marked as Not held on the day before, and comes after all.</summary>
    [Fact]
    public async Task NotHeldOnTheDayBefore_AndSetBackOnTheDay_BothWereThere()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Wednesday));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, salems));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");

        await ReadAsync(TrySetBackAsync(huda, salems));

        Assert.Equal((2, 0), await StoredAsync());
        foreach (JsonElement session in new[] { salems, others })
        {
            await ReadAsync(TryEnterAsHeldAsync(huda, session));
            Assert.True(await IsSharedAsync(huda, session));
        }
    }

    /// <summary>The group of Wednesday starts on Tuesday.</summary>
    [Fact]
    public async Task StartedBeforeItsDay_UndoneAndMarked_HeIsAbsent_UntilHeIsSetBack()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Wednesday));
        await ReadAsync(TryStartAsync(g.Mohamed, salems));
        await ReadAsync(TryStartAsync(g.Mohamed, others));
        await ReadAsync(TryUndoAsync(g.Mohamed, salems));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, salems));
        Assert.False(await IsSharedAsync(g.Huda, others));

        await ReadAsync(TrySetBackAsync(g.Mohamed, salems));
        await ReadAsync(TryStartAsync(g.Mohamed, salems));

        Assert.True(await IsSharedAsync(g.Huda, salems));
        Assert.True(await IsSharedAsync(g.Huda, others));
    }

    [Theory]
    [InlineData("a substitute")]
    [InlineData("taken out of the group")]
    public async Task WhoIsTakenOutBeforeTheDay_IsNoneOfTheGroup(string how)
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Wednesday);
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, items);
        await ReadAsync(how == "a substitute" ? TrySubstituteAsync(g.Huda, salems, ramiId) : TryLeaveAsync(g.Huda, items.Salems));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");

        await ReadAsync(TryEnterAsHeldAsync(huda, others));

        Assert.False(await IsSharedAsync(huda, others));
    }

    /// <summary>Salem has another session that is recorded, so with fewer sessions the one of the group would go.</summary>
    [Fact]
    public async Task FewerSessions_LeaveTheOneOfTheGroup_WhoseDayHasCome()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Today));
        JsonElement second = (await SessionsOfAsync(g.Huda, g.P.Iep, g.P.Speech)).Single(s => NumberIn(s) == 2);
        await StartAndLeaveAsync(g.Mohamed, second);

        JsonElement refused = await ReadAsync(TryTotalAsync(g.Huda, g.P.Iep, g.P.Speech, 1, Today), HttpStatusCode.Conflict);
        Assert.Equal(("iep.sessions.total_below_recorded", 2), (Text(refused, "code"), Number(refused, "recorded")));
        await ReadAsync(TryTotalAsync(g.Huda, g.P.Iep, g.P.Speech, 2));

        Assert.Equal("Planned", Text(await ReadSessionAsync(g.Huda, salems), "status"));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));
        Assert.True(await IsSharedAsync(g.Huda, others));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOneOfAnErasedStudent_LeavesTheDoubt_UnlessAPersonSaidThatTheyWereNotThere(bool wasAbsent)
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Today));
        if (wasAbsent)
        {
            await ReadAsync(TryNotHeldAsync(g.Mohamed, salems));
        }

        await Factory.Services.EraseAsync(g.Salem, ErasureParts.All);

        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));

        Assert.Equal(!wasAbsent, await IsSharedAsync(g.Huda, others));
    }

    /// <summary>Whoever puts him into another group says that he was not in this one.</summary>
    [Fact]
    public async Task WhoWasMovedToAnotherGroupOnTheDay_WasNotThere()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Today);
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, items);
        await ReadAsync(TryJoinAsync(g.Huda, items.Salems, ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Today))));

        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, salems));

        Assert.False(await IsSharedAsync(g.Huda, others));
        Assert.True(await IsSharedAsync(g.Huda, salems));
    }

    /// <summary>The two are of two students, so only the lock of the group keeps the one from missing the other. "Not held" also takes the other one out of the group,
    /// so a start that has read it before is refused, and sent again.</summary>
    [Theory]
    [InlineData("Not held", true)]
    [InlineData("Not held", false)]
    [InlineData("set back", true)]
    [InlineData("set back", false)]
    public async Task AStart_AndWhatIsSaidOfTheOtherOneAtOnce_SeeEachOther(string what, bool startFirst)
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Today);
        Guid group = GroupOf(items.Salems);
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, items);
        if (what == "set back")
        {
            await ReadAsync(TryNotHeldAsync(g.Mohamed, salems));
        }

        Func<Task<HttpResponseMessage>> start = () => TryEnterAsHeldAsync(g.Mohamed, others);
        Func<Task<HttpResponseMessage>> say = () => what == "set back" ? TrySetBackAsync(g.Huda, salems) : TryNotHeldAsync(g.Huda, salems);

        Func<Task<HttpResponseMessage>>[] both = startFirst ? [start, say] : [say, start];
        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.session_group", group))], both);

        foreach ((Func<Task<HttpResponseMessage>> send, HttpResponseMessage answer) in both.Zip(answers))
        {
            await ReadAsync(what == "Not held" && send == start && answer.StatusCode == HttpStatusCode.Conflict ? send() : Task.FromResult(answer));
        }

        Assert.Equal(what == "set back", await IsSharedAsync(g.Huda, others));
    }

    // ---- what a Supervisor decides, and what a move brings

    /// <summary>He goes to another day and to somebody else in one step, and then it turns out that he was there after all.</summary>
    [Fact]
    public async Task AnotherDayWithAnotherPerson_CountsAsNotThere_UntilTheSessionWasHeldOnTheOldDay()
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Today));

        await ReadAsync(SendVersionedAsync(
            g.Huda, HttpMethod.Put, SessionUrl(salems, "/planned-date"), new { plannedDate = Wednesday, holderId = ramiId }, null));

        Assert.Equal((0, 0), await StoredAsync());
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));
        Assert.False(await IsSharedAsync(g.Huda, others));

        await ReadAsync(TryStartAsync(rami, salems));
        await ReadAsync(TryRecordAsync(rami, salems, RecordOf(Today, 45, null, null)));
        Assert.True(await IsSharedAsync(g.Huda, salems));
        Assert.True(await IsSharedAsync(g.Huda, others));
    }

    [Fact]
    public async Task HandedBackToItsProvider_ItIsNotInTheGroupByItself_AndBothCanHaveBeenThere()
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Today));
        await ReadAsync(TrySubstituteAsync(g.Huda, salems, ramiId));
        await ReadAsync(TrySubstituteAsync(g.Huda, salems, null));

        Assert.Equal((0, 0), await StoredAsync());
        foreach (JsonElement session in new[] { salems, others })
        {
            await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, session));
            Assert.True(await IsSharedAsync(g.Huda, session));
        }
    }

    [Fact]
    public async Task AMoveOfBranch_TakesTheRoom_AndLeavesWhichGroupItWas()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, _) = await SessionsAsync(g, await GroupedAsync(g, Today, await RoomAsync(g.Huda, "Blue")));
        await MoveBranchAsync(g.P.World);
        await DeliverMoveAsync(g.Salem);

        Assert.Equal($"- {Today}", await Factory.ScalarAsync<string>(
            """select concat(coalesce("RoomId"::text, '-'), ' ', "FormerGroupDay") from iep.iep_sessions where "Id" = @id""", ("id", Id(salems))));
        await ReadAsync(TryEnterAsHeldAsync(g.P.World.Omar, salems));
        Assert.True(await IsSharedAsync(g.P.World.Omar, salems));
    }

    /// <summary>While he was marked as Not held, his service got another provider, to whom the session goes now. A group has one teacher.</summary>
    [Fact]
    public async Task SetBack_ToAnotherProvider_ItStaysOut_AndBothCanHaveBeenThere()
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        (JsonElement salems, JsonElement others) = await SessionsAsync(g, await GroupedAsync(g, Today));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, salems));
        await ReadAsync(TryPutAsync(g.Huda, g.P.Iep, UrlOf(g.P.Speech, "/provider"), new { providerId = ramiId }));
        await ReadAsync(TryEnterAsHeldAsync(g.Mohamed, others));
        Assert.False(await IsSharedAsync(g.Huda, others));

        JsonElement back = await ReadAsync(TrySetBackAsync(g.Huda, salems));

        Assert.Equal(ramiId, Id(back.GetProperty("provider")));
        Assert.True(IsNull(ItemOf(await ScheduleAsync(g.Huda, Today), salems), "groupId"));
        Assert.Equal(["TeacherChanged 1 >"], await LogAsync(g, 1));
        Assert.True(await IsSharedAsync(g.Huda, others));

        static JsonElement ItemOf(JsonElement week, JsonElement session) => ItemsOfWeek(week).Single(i => SessionOf(i) == Id(session));
    }

    // ---- set back, by the rules of the week

    [Fact]
    public async Task SetBack_IntoAGroupWithAnotherRoomByNow_IsInTheLog_AndTheTeacherIsTold()
    {
        using GroupWorld g = await GroupWorldAsync();
        (Guid blue, Guid green) = (await RoomAsync(g.Huda, "Blue"), await RoomAsync(g.Huda, "Green"));
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Today, blue);
        JsonElement salems = await SessionOfItemAsync(g.Huda, items.Salems);
        await ReadAsync(TryNotHeldAsync(g.Huda, salems));
        await ReadAsync(TryChangeAsync(g.Huda, items.Others, Today, green));
        await DrainOutboxAsync();
        using (HttpResponseMessage read = await g.Mohamed.PostAsJsonAsync(TestApi.Url("/api/v1/notifications/me/read-all"), new { }))
        {
            read.EnsureSuccessStatusCode();
        }

        int told = (await ToldAsync(g.Mohamed, ChangedKey)).Length;

        await ReadAsync(TrySetBackAsync(g.Huda, salems));

        JsonElement week = await ScheduleAsync(g.Huda, Today);
        Assert.Equal(("1+1*", "Green", "Green"), (GroupsIn(week, g), RoomOf(ItemIn(week, items.Salems)), RoomOf(ItemIn(week, items.Others))));
        Assert.Equal(["Grouped 1 Blue>Green"], await LogAsync(g, 1));
        await DrainOutboxAsync();
        Assert.Equal(told + 1, (await ToldAsync(g.Mohamed, ChangedKey)).Length);
    }

    [Fact]
    public async Task SetBack_AStudentWhoHasAnotherSessionInTheGroupByNow_StaysOut()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Today);
        await ReadAsync(TryJoinAsync(g.Huda, ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Today)), items.Others));
        JsonElement salems = await SessionOfItemAsync(g.Huda, items.Salems);
        await ReadAsync(TryNotHeldAsync(g.Huda, salems));
        await ReadAsync(TryJoinAsync(g.Huda, ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Today)), items.Others));

        await ReadAsync(TrySetBackAsync(g.Huda, salems));

        Assert.Equal("2+1*+1*", await GroupsAsync(g, Today));
    }

    [Fact]
    public async Task SetBack_BringsNobodyAlongWhoWasTakenOutByHand()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement Salems, JsonElement Others) items = await GroupedAsync(g, Today);
        JsonElement third = ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Today));
        await ReadAsync(TryJoinAsync(g.Huda, third, items.Others));
        await ReadAsync(TryLeaveAsync(g.Huda, third));
        JsonElement salems = await SessionOfItemAsync(g.Huda, items.Salems);
        await ReadAsync(TryNotHeldAsync(g.Huda, salems));
        Assert.Equal((0, 0), await StoredAsync());

        await ReadAsync(TrySetBackAsync(g.Huda, salems));

        Assert.Equal((2, 0), await StoredAsync());
        Assert.True(IsNull(ItemIn(await ScheduleAsync(g.Huda, Today), third), "groupId"));
    }
}
