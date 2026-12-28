using System.Net;
using System.Text.Json;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Students.Contracts.Enrolments;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 96: the groups that a Supervisor makes in the Class Schedule, what they count, and what takes a session out of one.</summary>
public sealed class ClassScheduleGroupTests(ApiFactory factory) : SessionGroupTestBase(factory)
{
    private const string NoGroupService = "iep.session_groups.not_a_group_service";
    private const string AnotherTeacher = "iep.session_groups.another_teacher";
    private const string AnotherDay = "iep.session_groups.another_day";
    private const string SameStudent = "iep.session_groups.same_student";
    private const string ApproveFirst = "iep.session_groups.approve_first";

    [Fact]
    public async Task OnlyWhatCanReallyJoin_IsOffered_AndTheRestIsRefused()
    {
        using GroupWorld g = await GroupWorldAsync();
        (HttpClient ramis, Guid ramiId, JsonElement motor) = await RamiAsync(g.P);
        using HttpClient rami = ramis;
        await AddMemberAsync(g.Huda, g.Other.Id, ramiId);
        JsonElement[] others = await SessionsOfAsync(g.Huda, g.Other.Iep, g.Other.Service);
        await ReadAsync(TrySubstituteAsync(g.Huda, others[2], ramiId));
        JsonElement salems = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Wednesday));
        JsonElement later = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Thursday));
        JsonElement single = ItemOfEdit(await PlaceAsync(g.Huda, Id(motor), Wednesday));
        JsonElement first = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));
        JsonElement second = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));
        JsonElement ofRami = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));
        Assert.Equal((true, true, false), (Is(salems, "isGroupService"), Is(first, "isGroupService"), Is(single, "isGroupService")));

        JsonElement choice = await GetAsync(g.Huda, GroupUrl(salems));
        Assert.True(IsNull(choice, "groupId"));
        Assert.Empty(ListIn(choice, "members"));
        Assert.Equal(new[] { SessionOf(first), SessionOf(second) }.Order(), ListIn(choice, "canJoin").Select(SessionOf).Order());
        Assert.All(ListIn(choice, "canJoin"), s => Assert.Equal((g.Other.Id, 45), (Id(s.GetProperty("student")), Number(s, "minutes") ?? 0)));
        foreach (JsonElement none in new[] { single, later })
        {
            Assert.Empty(ListIn(await GetAsync(g.Huda, GroupUrl(none)), "canJoin"));
        }

        await AssertRefusedAsync(NoGroupService, TryJoinAsync(g.Huda, single, salems));
        await AssertRefusedAsync(NoGroupService, TryJoinAsync(g.Huda, salems, single));
        await AssertRefusedAsync(AnotherTeacher, TryJoinAsync(g.Huda, ofRami, salems));
        await AssertRefusedAsync(AnotherDay, TryJoinAsync(g.Huda, first, later));
        await AssertRefusedAsync(SameStudent, TryJoinAsync(g.Huda, first, second));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryJoinAsync(g.Huda, first, salems, Version(first) + 1));
        await AssertInvalidAsync(SendVersionedAsync(g.Huda, HttpMethod.Put, GroupUrl(first), new { }, null), "withSessionId");
        await ReadAsync(TryTakeOutAsync(g.Huda, later));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, TryJoinAsync(g.Huda, first, later));
        Assert.Equal((0, 0), await StoredAsync());

        JsonElement joined = await ReadAsync(TryJoinAsync(g.Huda, first, salems, Version(first)));

        // The answer has the other one too, whose version is another one by it.
        Assert.Equal(GroupOf(ItemOfEdit(joined)), GroupOf(ListIn(joined, "around").Single(i => SessionOf(i) == SessionOf(salems))));
        Assert.Equal("1+1*", await GroupsAsync(g));
        await AssertRefusedAsync(SameStudent, TryJoinAsync(g.Huda, second, salems));
        choice = await GetAsync(g.Huda, GroupUrl(salems));
        Assert.Equal(SessionOf(first), SessionOf(Assert.Single(ListIn(choice, "members"))));
        Assert.Empty(ListIn(choice, "canJoin"));

        // The same again changes nothing.
        await ReadAsync(TryJoinAsync(g.Huda, first, salems));
        Assert.Equal("1+1*", await GroupsAsync(g));
        await ReadAsync(TryStartAsync(g.Mohamed, others[1]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, TryJoinAsync(g.Huda, second, salems));
    }

    [Fact]
    public async Task InADraft_AGroupChangesNothingOutsideIt_AndTheApprovalPutsItInForce()
    {
        using GroupWorld g = await GroupWorldAsync();
        Guid blue = await RoomAsync(g.Huda, "Blue");
        JsonElement salems = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Wednesday, blue));
        JsonElement others = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday, await RoomAsync(g.Huda, "Red")));
        await DrainOutboxAsync(); // what the set-up tells
        string[] before = await AnswersAsync();

        JsonElement joined = ItemOfEdit(await ReadAsync(TryJoinAsync(g.Huda, others, salems)));

        // It has the Room of the one that it came to.
        Assert.Equal(("Blue", true), (RoomOf(joined), Is(joined, "isDraft")));
        Assert.Equal((0, 2), await StoredAsync());
        await DrainOutboxAsync();
        Assert.Equal(before, await AnswersAsync());
        Assert.Empty(await ChangesOfWeekAsync(g.Huda));

        Assert.Equal("1+1*", GroupsIn(await ApproveWeekAsync(g.Huda), g));
        Assert.Equal((2, 0), await StoredAsync());
        Assert.Equal((Wednesday, Wednesday), (
            Text(await SessionOfItemAsync(g.Mohamed, salems), "plannedDate"), Text(await SessionOfItemAsync(g.Mohamed, others), "plannedDate")));

        async Task<string[]> AnswersAsync()
        {
            List<string> answers = [];
            foreach (string url in new[]
            {
                MyToday, MyWeek, IepUrl(Id(g.P.Iep)), $"{IepUrl(Id(g.P.Iep))}/history?pageSize=100", SessionsUrl(g.P.Iep), SessionsUrl(g.Other.Iep),
                $"/api/v1/iep/sessions/{SessionOf(salems)}", $"/api/v1/iep/sessions/{SessionOf(others)}", "/api/v1/notifications/me",
            })
            {
                answers.Add((await GetAsync(g.Mohamed, url)).GetRawText());
            }

            return [.. answers];
        }
    }

    [Fact]
    public async Task InAnApprovedWeek_GroupingIsLoggedForEachSession_AndTheTeacherIsTold()
    {
        using GroupWorld g = await GroupWorldAsync();
        JsonElement salems = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Wednesday, await RoomAsync(g.Huda, "Blue")));
        JsonElement others = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));
        await ApproveWeekAsync(g.Huda);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(g.Mohamed, ChangedKey));
        int lines = (await HistoryAsync(g.Huda, g.P.Iep)).Length;

        await ReadAsync(TryJoinAsync(g.Huda, others, salems));

        Assert.Equal(["Grouped 1 Blue>Blue", "Grouped 1* >Blue"], await LogAsync(g, 2));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(g.Mohamed, ChangedKey));

        // The last one is in no group either. Both keep the day and the Room.
        JsonElement left = ItemOfEdit(await ReadAsync(TryLeaveAsync(g.Huda, others)));
        Assert.Equal((true, Wednesday, "Blue"), (IsNull(left, "groupId"), Text(left, "day"), RoomOf(left)));
        Assert.Equal(["Ungrouped 1 Blue>Blue", "Ungrouped 1* Blue>Blue"], await LogAsync(g, 2));
        Assert.Equal((0, 0), await StoredAsync());
        Assert.Equal($"1@{Wednesday} 1@{Wednesday}", LineOf(await ScheduleAsync(g.Huda)));
        Assert.Equal(4, (await ChangesOfWeekAsync(g.Huda)).Length);

        // The history of an IEP is read by who does not know of the group.
        Assert.Equal(lines, (await HistoryAsync(g.Huda, g.P.Iep)).Length);
    }

    [Fact]
    public async Task AnotherRoom_IsThatOfAllOfTheGroup_OrOfNone()
    {
        using GroupWorld g = await GroupWorldAsync();
        (HttpClient ramis, _, JsonElement motor) = await RamiAsync(g.P);
        using HttpClient rami = ramis;
        await SetLengthAsync(g.Huda, 100);
        (Guid green, Guid red) = (await RoomAsync(g.Huda, "Green"), await RoomAsync(g.Huda, "Red"));
        await PlaceAsync(g.Huda, Id(motor), Wednesday, red);
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Wednesday, await RoomAsync(g.Huda, "Blue"));

        await ReadAsync(TryChangeAsync(g.Huda, salems, Wednesday, green));
        Assert.Equal(("Green", "Green", "1+1*"), await RoomsAsync());
        Assert.Equal(["Changed 1 Blue>Green", "Changed 1* Blue>Green"], await LogAsync(g, 2));

        await SetLengthAsync(g.Huda, 60);
        await AssertRefusedAsync(RoomFull, TryChangeAsync(g.Huda, others, Wednesday, red));
        await SetLengthAsync(g.Huda, 100);

        // One that was started has the Room in which it was held, so the group has.
        await ReadAsync(TryStartAsync(g.Mohamed, await SessionOfItemAsync(g.Mohamed, others)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, TryChangeAsync(g.Huda, salems, Wednesday, red));
        Assert.Equal(("Green", "Green", "1+1*"), await RoomsAsync());

        async Task<(string?, string?, string)> RoomsAsync()
        {
            JsonElement week = await ScheduleAsync(g.Huda);
            return (RoomOf(ItemIn(week, salems)), RoomOf(ItemIn(week, others)), GroupsIn(week, g));
        }
    }

    [Fact]
    public async Task AGroup_TakesTheMinutesOfOneSession_OfTheDayOfItsTeacher()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent third = await AnotherAsync(g.P, "1800000003");
        await SetLengthAsync(g.Huda, 100);
        JsonElement salems = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Wednesday));
        JsonElement others = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));
        Assert.Equal((2, 90, false), DayOf(await ScheduleAsync(g.Huda), g.P.MohamedId, Wednesday));
        await AssertRefusedAsync(TeacherFull, TryPlaceAsync(g.Huda, Id(third.Service), Wednesday));

        Assert.Equal((2, 45, false), DayOf(await ReadAsync(TryJoinAsync(g.Huda, others, salems)), g.P.MohamedId, Wednesday));

        await PlaceAsync(g.Huda, Id(third.Service), Wednesday);
        JsonElement week = await ScheduleAsync(g.Huda);
        Assert.Equal((3, 90, false), DayOf(week, g.P.MohamedId, Wednesday));
        Assert.Empty(ProblemsIn(week));

        // Taken out of the group it keeps the day, which is too long then. The approval says so.
        await ReadAsync(TryLeaveAsync(g.Huda, others));
        week = await ScheduleAsync(g.Huda);
        Assert.Equal((3, 135, false), DayOf(week, g.P.MohamedId, Wednesday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, HasProblems, TryApproveWeekAsync(g.Huda, Wednesday, VersionOf(week)));
        await ReadAsync(TryJoinAsync(g.Huda, others, salems));
        await ApproveWeekAsync(g.Huda);
    }

    [Fact]
    public async Task ASessionInForce_AndOneOfTheDraft_AreNoGroup()
    {
        using GroupWorld g = await GroupWorldAsync();
        await PlanAsync(g.Huda, g.P.Iep, g.P.Speech, (1, Wednesday));
        JsonElement others = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));
        JsonElement salems = ItemsOfWeek(await ScheduleAsync(g.Huda)).Single(i => !Is(i, "isDraft"));

        foreach ((JsonElement item, JsonElement with) in new[] { (salems, others), (others, salems) })
        {
            Assert.Empty(ListIn(await GetAsync(g.Huda, GroupUrl(item)), "canJoin"));
            await AssertRefusedAsync(HttpStatusCode.Conflict, ApproveFirst, TryJoinAsync(g.Huda, item, with));
        }

        await ApproveWeekAsync(g.Huda);
        await ReadAsync(TryJoinAsync(g.Huda, others, salems));
        Assert.Equal("1+1*", await GroupsAsync(g));
    }

    /// <summary>With two in the group the last one is in none either, and with three the others stay together.</summary>
    [Theory]
    [InlineData("another day", false)]
    [InlineData("another day", true)]
    [InlineData("a date from the IEP", false)]
    [InlineData("taken out", false)]
    [InlineData("a substitute", false)]
    [InlineData("a substitute", true)]
    [InlineData("another provider", false)]
    [InlineData("fewer sessions", false)]
    [InlineData("Not held", false)]
    [InlineData("Not held", true)]
    [InlineData("the end of the IEP", false)]
    [InlineData("the end of the IEP", true)]
    [InlineData("a move to another branch", false)]
    [InlineData("a move to another branch", true)]
    public async Task WhatTakesASessionElsewhere_TakesItOutOfItsGroup(string what, bool areThree)
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        // Before the group: another student gets the sessions of Salem as they are, the group too.
        GroupStudent? another = areThree ? await AnotherAsync(g.P, "1800000003") : null;
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Wednesday);
        if (another is not null)
        {
            JsonElement third = ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Wednesday));
            await ReadAsync(TryJoinAsync(g.Huda, third, others));
        }

        await DoAsync();

        Assert.Equal((areThree ? 2 : 0, 0), await StoredAsync());
        Assert.Equal(areThree ? "1*+1*" : "", await GroupsAsync(g));

        async Task DoAsync()
        {
            JsonElement session = await SessionOfItemAsync(g.Huda, salems);
            switch (what)
            {
                case "another day":
                    await ReadAsync(TryChangeAsync(g.Huda, salems, Thursday));
                    break;
                case "a date from the IEP":
                    await ReadAsync(TryPlanAsync(g.Huda, session, NextMonday));
                    break;
                case "taken out":
                    await ReadAsync(TryTakeOutAsync(g.Huda, salems));
                    break;
                case "a substitute":
                    await ReadAsync(TrySubstituteAsync(g.Huda, session, ramiId));
                    break;
                case "another provider":
                    await ReadAsync(TryPutAsync(g.Huda, g.P.Iep, UrlOf(g.P.Speech, "/provider"), new { providerId = ramiId }));
                    break;
                case "fewer sessions":
                    // The latest day goes first, and that is the one of the group.
                    await PlanAsync(g.Huda, g.P.Iep, g.P.Speech, (2, Today));
                    await ReadAsync(TryTotalAsync(g.Huda, g.P.Iep, g.P.Speech, 1, Wednesday));
                    break;
                case "Not held":
                    session = await ReadAsync(TryNotHeldAsync(g.Mohamed, session));

                    // It does not come back by itself.
                    await ReadAsync(TrySetBackAsync(g.Mohamed, session));
                    break;
                case "the end of the IEP":
                    await ReadAsync(TryCancelIepAsync(g.Huda, g.P.Iep));
                    break;
                default:
                    await MoveBranchAsync(g.P.World);
                    Assert.Equal(areThree ? "1*+1*" : "", await GroupsAsync(g));
                    await DeliverMoveAsync(g.Salem);
                    break;
            }
        }
    }

    /// <summary>Omar is the Supervisor of the new branch. Whatever became of the session that was started, the two who stay are a group that is started and
    /// changed as before.</summary>
    [Theory]
    [InlineData("still open")]
    [InlineData("saved for later")]
    [InlineData("of an IEP that ended")]
    public async Task OneThatWasStarted_LeavesTheGroupForGood_WhenItsStudentMoves(string how)
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        JsonElement third = ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Today));
        Guid group = GroupOf(ItemOfEdit(await ReadAsync(TryJoinAsync(g.Huda, third, others))));
        JsonElement session = await SessionOfItemAsync(g.Huda, salems);
        if (how == "still open")
        {
            await ReadAsync(TryStartAsync(g.Mohamed, session));
        }
        else
        {
            await StartAndLeaveAsync(g.Mohamed, session);
        }

        if (how == "of an IEP that ended")
        {
            await ReadAsync(TryCancelIepAsync(g.Huda, g.P.Iep));
        }

        await MoveBranchAsync(g.P.World);
        await DeliverMoveAsync(g.Salem);

        // Nothing touches one that is open: somebody can be saving it. It leaves with the save that closes it.
        Assert.Equal((how == "still open" ? 3 : 2, 0), await StoredAsync());
        if (how == "of an IEP that ended")
        {
            await ReadAsync(TryReopenAsync(g.P.World.Omar, g.P.Iep, End));
        }

        Assert.Equal("Planned", Text(await ReadAsync(TryUndoAsync(g.P.World.Omar, session)), "status"));
        Assert.Equal((2, 0), await StoredAsync());

        JsonElement row = Assert.Single(ListIn(await GetAsync(g.Mohamed, MyToday), "rows"));
        Assert.Equal((group, true), (GroupOf(row), Is(row, "canStart")));
        Assert.Equal(2, ListIn(await ReadAsync(TryStartGroupAsync(g.Mohamed, group)), "sessions").Length);
        foreach (JsonElement started in new[] { others, third })
        {
            await ReadAsync(TryUndoAsync(g.Mohamed, await SessionOfItemAsync(g.Mohamed, started)));
        }

        await ReadAsync(TryLeaveAsync(g.Huda, others));
        Assert.Equal((0, 0), await StoredAsync());
    }

    /// <summary>With two in the group the one who stays is in none, also while the session of the student who moved is still open.</summary>
    [Fact]
    public async Task WhoStaysBehindAlone_WhenTheStudentOfAnOpenSessionMoves_IsInNoGroup()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        JsonElement session = await SessionOfItemAsync(g.Huda, salems);
        await ReadAsync(TryStartAsync(g.Mohamed, session));

        await MoveBranchAsync(g.P.World);
        await DeliverMoveAsync(g.Salem);

        Assert.Equal((1, 0), await StoredAsync());
        await ReadAsync(TryUndoAsync(g.P.World.Omar, session));
        Assert.Equal((0, 0), await StoredAsync());
        Assert.True(IsNull(Assert.Single(ListIn(await GetAsync(g.Mohamed, MyToday), "rows")), "groupId"));
        await ReadAsync(TryStartAsync(g.Mohamed, await SessionOfItemAsync(g.Mohamed, others)));
    }

    [Fact]
    public async Task InADraftToo_ASubstituteAndTheEndOfTheIep_TakeAPlaceOutOfItsGroup()
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        JsonElement salems = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Wednesday));
        JsonElement others = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));
        await ReadAsync(TryJoinAsync(g.Huda, others, salems));
        JsonElement session = await SessionOfItemAsync(g.Huda, salems);

        await ReadAsync(TrySubstituteAsync(g.Huda, session, ramiId));
        Assert.Equal((0, 0), await StoredAsync());
        await ReadAsync(TrySubstituteAsync(g.Huda, session, null));
        Assert.Equal("", await GroupsAsync(g));

        await ReadAsync(TryJoinAsync(g.Huda, others, salems));
        await ReadAsync(TryChangeAsync(g.Huda, salems, Thursday));
        Assert.Equal((0, 0), await StoredAsync());
        await ReadAsync(TryChangeAsync(g.Huda, salems, Wednesday));
        await ReadAsync(TryJoinAsync(g.Huda, salems, others));
        await ReadAsync(TryCancelIepAsync(g.Huda, g.P.Iep));
        Assert.Equal((0, 0), await StoredAsync());
    }

    [Fact]
    public async Task ASessionThatGoesToAnotherGroup_LeavesTheOneItHad()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent third = await AnotherAsync(g.P, "1800000003");
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Wednesday);
        JsonElement last = ItemOfEdit(await PlaceAsync(g.Huda, Id(third.Service), Wednesday));

        await ReadAsync(TryJoinAsync(g.Huda, others, last));

        Assert.Equal("1*+1*", await GroupsAsync(g));
        Assert.True(IsNull(ItemIn(await ScheduleAsync(g.Huda), salems), "groupId"));
        Assert.Equal((2, 0), await StoredAsync());
    }

    [Fact]
    public async Task OnlyWhoMayChangeTheClassSchedule_MakesAGroup()
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient sara = await SaraAsync();
        JsonElement salems = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, Wednesday));
        JsonElement others = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), Wednesday));

        foreach ((HttpClient client, HttpStatusCode refused) in new[]
        {
            (g.Mohamed, HttpStatusCode.Forbidden), (guardian, HttpStatusCode.Forbidden), (sara, HttpStatusCode.Forbidden),
            (g.P.World.Omar, HttpStatusCode.NotFound),
        })
        {
            using HttpResponseMessage read = await client.GetAsync(TestApi.Url(GroupUrl(salems)));
            using HttpResponseMessage join = await TryJoinAsync(client, others, salems);
            using HttpResponseMessage leave = await TryLeaveAsync(client, others);
            Assert.Equal([refused, refused, refused], new[] { read, join, leave }.Select(a => a.StatusCode));
        }

        Assert.Equal((0, 0), await StoredAsync());
        await ReadAsync(TryJoinAsync(g.P.Layla, others, salems));
        Assert.Equal("1+1*", await GroupsAsync(g));
    }

    /// <summary>Each has the lock of their own student alone. The second finds what the first left.</summary>
    [Fact]
    public async Task OfThreeInAGroup_TwoWhoLeaveAtOnce_LeaveNoneBehindInIt()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Wednesday);
        JsonElement third = ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Wednesday));
        Guid group = GroupOf(ItemOfEdit(await ReadAsync(TryJoinAsync(g.Huda, third, salems))));
        (JsonElement first, JsonElement second) = (await SessionOfItemAsync(g.Mohamed, salems), await SessionOfItemAsync(g.Mohamed, others));

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.session_group", group))],
            () => TryNotHeldAsync(g.Mohamed, first), () => TryNotHeldAsync(g.Huda, second));

        foreach (HttpResponseMessage answer in answers)
        {
            await ReadAsync(Task.FromResult(answer));
        }

        Assert.Equal((0, 0), await StoredAsync());
    }

    /// <summary>Salem's session is marked as Not held while another one comes to it, or to the one beside it. Whoever is first, his is in no group, and no other
    /// one is in a group by itself.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task OneThatJoins_WhileAnotherLeaves_IsInAGroupWithWhoIsThere_OrInNone(bool joinsFirst, bool joinsWhoLeaves)
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent another = await AnotherAsync(g.P, "1800000003");
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Wednesday);
        JsonElement third = ItemOfEdit(await PlaceAsync(g.Huda, Id(another.Service), Wednesday));
        JsonElement session = await SessionOfItemAsync(g.Mohamed, salems);
        Task<HttpResponseMessage> JoinAsync() => TryJoinAsync(g.Huda, third, joinsWhoLeaves ? salems : others);
        Task<HttpResponseMessage> LeaveAsync() => TryNotHeldAsync(g.Mohamed, session);

        HttpResponseMessage[] answers = await InTurnAsync(g.P.World, joinsFirst ? [JoinAsync, LeaveAsync] : [LeaveAsync, JoinAsync]);

        (HttpResponseMessage join, HttpResponseMessage leave) = joinsFirst ? (answers[0], answers[1]) : (answers[1], answers[0]);
        await ReadAsync(Task.FromResult(leave));
        bool isTooLate = !joinsFirst && joinsWhoLeaves;
        if (isTooLate)
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, Task.FromResult(join));
        }
        else
        {
            await ReadAsync(Task.FromResult(join));
        }

        Assert.Equal((isTooLate ? 0 : 2, 0), await StoredAsync());
        Assert.Equal(isTooLate ? "" : "1*+1*", await GroupsAsync(g));
    }

    /// <summary>The newest lines of the log by the kind, the session and its Room before and after, in the order of the students.</summary>
    private async Task<string[]> LogAsync(GroupWorld g, int newest) =>
    [
        .. (await ChangesOfWeekAsync(g.Huda)).Take(newest).OrderBy(c => Id(c.GetProperty("student")) != g.Salem).Select(c =>
            $"{Text(c, "kind")} {NumberIn(c)}{(Id(c.GetProperty("student")) == g.Salem ? "" : "*")} "
            + $"{Text(c.GetProperty("before"), "room")}>{Text(c.GetProperty("after"), "room")}"),
    ];

    /// <summary>What Students says of a move, once: the test moves the student in the database.</summary>
    private async Task DeliverMoveAsync(Guid student)
    {
        StudentMoved moved = new(Guid.CreateVersion7(), Factory.Clock.GetUtcNow(), student, Guid.CreateVersion7(), Riyadh, Jeddah);
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        foreach (IIntegrationEventHandler<StudentMoved> handler in scope.ServiceProvider.GetServices<IIntegrationEventHandler<StudentMoved>>())
        {
            await handler.HandleAsync(moved, CancellationToken.None);
        }
    }
}
