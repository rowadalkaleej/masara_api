using System.Net;
using System.Text.Json;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 96: a teacher starts the sessions of a group together and records each student by itself, and nobody else finds out who else is in
/// it.</summary>
public sealed class GroupSessionTests(ApiFactory factory) : SessionGroupTestBase(factory)
{
    private const string StudentBusy = "iep.sessions.student_busy";
    private const string TeacherBusy = "iep.sessions.teacher_busy";
    private const string RoomBusy = "iep.sessions.room_busy";

    [Fact]
    public async Task AGroup_IsOneRow_StartsWithOneStep_AndEachStudentIsRecordedByItself()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today, await RoomAsync(g.Huda, "Blue"));
        Guid group = GroupOf(salems);
        await PlanAsync(g.Huda, g.P.Iep, g.P.Speech, (2, Today));

        // With the single one there are two rows.
        JsonElement today = await GetAsync(g.Mohamed, MyToday);
        Assert.Equal((2, 2), (Number(today, "left"), ListIn(today, "rows").Length));
        JsonElement row = ListIn(today, "rows")[0];
        Assert.Equal((group, "Blue", 1, true), (GroupOf(row), RoomOf(row), Number(row, "order"), Is(row, "canStart")));
        Assert.Equal(new[] { g.Salem, g.Other.Id }.Order(), ListIn(row, "sessions").Select(s => Id(s.GetProperty("student"))).Order());
        Assert.Empty(ListIn(row, "blockedBy"));
        JsonElement single = ListIn(today, "rows")[1];
        Assert.Equal((true, 2), (IsNull(single, "groupId"), NumberIn(Assert.Single(ListIn(single, "sessions")).GetProperty("session"))));
        JsonElement[] week = [.. ListIn(await GetAsync(g.Mohamed, MyWeek), "days").SelectMany(d => ListIn(d, "sessions"))];
        Assert.Equal([group, group], week.Where(s => !IsNull(s, "groupId")).Select(GroupOf));
        Assert.Equal(3, week.Length);

        JsonElement started = await ReadAsync(TryStartGroupAsync(g.Mohamed, group));

        Assert.Equal((group, "Blue"), (Id(started), RoomOf(started)));
        Assert.Equal(["Draft", "Draft"], ListIn(started, "sessions").Select(s => Text(s.GetProperty("session"), "status")));
        Assert.All(ListIn(started, "sessions"), s => Assert.True(!IsNull(s, "runningSince") && Is(s.GetProperty("session"), "canRecord")));
        today = await GetAsync(g.Mohamed, MyToday);
        Assert.Equal(1, Number(today, "left"));
        Assert.Equal([group, group], ListIn(today, "running").Select(GroupOf));
        Assert.Equal([StudentBusy, TeacherBusy], Strings(Assert.Single(ListIn(today, "rows")), "blockedBy"));
        Assert.Equal(["SessionStarted"], KindsOf(await HistoryAsync(g.Huda, g.P.Iep), 1));
        Assert.Equal(["SessionStarted"], KindsOf(await HistoryAsync(g.Huda, g.Other.Iep), 1));

        // What is saved for one is not there for the other one, and each has its own status.
        (JsonElement ofSalem, JsonElement ofOther) = (await SessionOfItemAsync(g.Mohamed, salems), await SessionOfItemAsync(g.Mohamed, others));
        JsonElement complete = await ReadAsync(TrySignSessionAsync(
            g.Mohamed, ofSalem, RecordOf(Today, 40, "SALEMS-NOTE", "SALEMS-INTERNAL", Score(Own(g.P.Iep, "Counts to ten"), 5))));
        Assert.Equal("Complete", Text(complete, "status"));
        JsonElement still = await ReadSessionAsync(g.Mohamed, ofOther);
        Assert.Equal((Version(ofOther), "Draft", false), (Version(still), Text(still, "status"), IsNull(still, "runningSince")));
        Assert.DoesNotContain("SALEMS", still.GetRawText(), StringComparison.Ordinal);

        // The one that still runs is in the group, although the other one is finished.
        Assert.Equal(group, GroupOf(Assert.Single(ListIn(await GetAsync(g.Mohamed, MyToday), "running"))));
        Assert.Equal("Incomplete", Text(await ReadAsync(TrySignSessionAsync(g.Mohamed, ofOther, Record(), finishLater: true)), "status"));

        // Each counts in its own service, and the group stays how it was held.
        Assert.Equal((1, 0), (await HeldAsync(g.P.Iep), await HeldAsync(g.Other.Iep)));
        Assert.Equal(["Complete", "Incomplete"], ListIn(await GetAsync(g.Mohamed, SessionGroupUrl(group)), "sessions")
            .Select(s => Text(s.GetProperty("session"), "status")!).Order());
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyStarted, TryStartGroupAsync(g.Mohamed, group));

        async Task<int?> HeldAsync(JsonElement iep) => Number(Assert.Single(ServicesIn(await WeekAsync(g.Huda, iep))), "held");
    }

    [Fact]
    public async Task WhileOneOfThemIsBusyElsewhere_NoneStarts_AndTheRefusalSaysWhich()
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        Guid blue = await RoomAsync(g.Huda, "Blue");
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today, blue);
        Guid group = GroupOf(salems);
        JsonElement[] sessions = await SessionsOfAsync(g.Huda, g.P.Iep, g.P.Speech);
        await ReadAsync(TrySubstituteAsync(g.Huda, sessions[1], ramiId));

        // Salem is with Rami.
        await ReadAsync(TryStartAsync(rami, sessions[1]));
        await AssertNoneStartsAsync(StudentBusy, SessionOf(salems), g.Salem);
        await ReadAsync(TryRecordAsync(rami, sessions[1], Record()));

        // Mohamed is with the other student outside the group. Which of the two sessions is named first is open: for one it is the student, for both the teacher.
        await ReadAsync(TryStartAsync(g.Mohamed, (await SessionsOfAsync(g.Huda, g.Other.Iep, g.Other.Service))[1]));
        JsonElement refused = await ReadAsync(TryStartGroupAsync(g.Mohamed, group), HttpStatusCode.Conflict);
        Assert.Contains(Text(refused, "code"), new[] { StudentBusy, TeacherBusy });
        Assert.False(IsNull(refused, "runningSessionId"));
        await ReadAsync(TryRecordAsync(g.Mohamed, (await SessionsOfAsync(g.Huda, g.Other.Iep, g.Other.Service))[1], Record()));

        // Another teacher has the Room, with a student who is in none of this.
        GroupStudent third = await AnotherAsync(g.P, "1800000003");
        await AddMemberAsync(g.Huda, third.Id, ramiId);
        JsonElement theirs = ItemOfEdit(await PlaceAsync(g.Huda, Id(third.Service), Today, blue));
        JsonElement session = await SessionOfItemAsync(g.Huda, theirs);
        await ReadAsync(TrySubstituteAsync(g.Huda, session, ramiId));
        await ReadAsync(TryStartAsync(rami, session));
        refused = await ReadAsync(TryStartGroupAsync(g.Mohamed, group), HttpStatusCode.Conflict);
        Assert.Equal((RoomBusy, "Blue"), (Text(refused, "code"), Text(refused, "roomName")));
        await ReadAsync(TryRecordAsync(rami, session, Record()));

        await ReadAsync(TryStartGroupAsync(g.Mohamed, group));

        async Task AssertNoneStartsAsync(string code, Guid which, Guid student)
        {
            JsonElement row = ListIn(await GetAsync(g.Mohamed, MyToday), "rows")[^1];
            Assert.Equal((group, false), (GroupOf(row), Is(row, "canStart")));
            Assert.Equal([code], Strings(row, "blockedBy"));
            JsonElement answer = await ReadAsync(TryStartGroupAsync(g.Mohamed, group), HttpStatusCode.Conflict);
            Assert.Equal((code, which, student), (Text(answer, "code"), answer.GetProperty("sessionId").GetGuid(), answer.GetProperty("studentId").GetGuid()));
            Assert.Equal("Planned", Text(await SessionOfItemAsync(g.Mohamed, others), "status"));
        }
    }

    [Fact]
    public async Task OneThatIsStartedAlone_IsInNobodysWay_AndTheGroupStartsTheOthers()
    {
        using GroupWorld g = await GroupWorldAsync();
        GroupStudent third = await AnotherAsync(g.P, "1800000003");
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today, await RoomAsync(g.Huda, "Blue"));
        Guid group = GroupOf(salems);
        JsonElement last = ItemOfEdit(await PlaceAsync(g.Huda, Id(third.Service), Today));
        await ReadAsync(TryJoinAsync(g.Huda, last, salems));

        await ReadAsync(TryStartAsync(g.Mohamed, await SessionOfItemAsync(g.Mohamed, salems)));
        await ReadAsync(TryStartAsync(g.Mohamed, await SessionOfItemAsync(g.Mohamed, others)));
        JsonElement row = Assert.Single(ListIn(await GetAsync(g.Mohamed, MyToday), "rows"));
        Assert.Equal((group, true, third.Id), (GroupOf(row), Is(row, "canStart"), Id(Assert.Single(ListIn(row, "sessions")).GetProperty("student"))));

        // The one that was started before goes on as it was.
        JsonElement before = await SessionOfItemAsync(g.Mohamed, salems);
        await ReadAsync(TryStartGroupAsync(g.Mohamed, group));
        Assert.Equal(before.GetRawText(), (await SessionOfItemAsync(g.Mohamed, salems)).GetRawText());
        JsonElement today = await GetAsync(g.Mohamed, MyToday);
        Assert.Equal((0, 3), (Number(today, "left"), ListIn(today, "running").Length));

        // Undone it is Planned in the group again. One that is alone among the Planned ones can be marked as Not held, and the others keep their group.
        JsonElement undone = await ReadAsync(TryUndoAsync(g.Mohamed, await SessionOfItemAsync(g.Mohamed, last)));
        Assert.Equal(group, GroupOf(Assert.Single(ListIn(await GetAsync(g.Mohamed, MyToday), "rows"))));
        await ReadAsync(TryNotHeldAsync(g.Mohamed, undone));
        Assert.Equal((2, 0), await StoredAsync());
        Assert.Equal("1+1*", await GroupsAsync(g, Today));

        // It is said of what is left open too long as well.
        Factory.Clock.Advance(TimeSpan.FromHours(3));
        using HttpClient mohamed = await MohamedAsync();
        today = await GetAsync(mohamed, MyToday);
        Assert.Empty(ListIn(today, "running"));
        Assert.Equal([group, group], ListIn(today, "leftOpen").Select(GroupOf));
    }

    [Fact]
    public async Task OfTwoStartsAtOnce_OneCounts()
    {
        using GroupWorld g = await GroupWorldAsync();
        Guid group = GroupOf((await GroupedAsync(g, Today)).Salems);

        HttpResponseMessage[] answers = await InTurnAsync(g.P.World, () => TryStartGroupAsync(g.Mohamed, group), () => TryStartGroupAsync(g.Huda, group));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        Assert.Equal(AlreadyStarted, await answers.Single(a => a.StatusCode == HttpStatusCode.Conflict).CodeAsync());
        Assert.Equal(2, await Factory.ScalarAsync<long>("select count(*) from iep.iep_sessions where \"RunningSince\" is not null"));
    }

    /// <summary>Whatever writes it: the sessions of a group run together, and one outside it does not run beside them.</summary>
    [Fact]
    public async Task TheDatabase_KeepsATeacherInOneGroupAtAMoment()
    {
        using GroupWorld g = await GroupWorldAsync();
        Guid group = GroupOf((await GroupedAsync(g, Today)).Salems);
        await ReadAsync(TryStartGroupAsync(g.Mohamed, group));

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(
            """
            update iep.iep_sessions set "Status" = 'Draft', "RecordedBy" = "ProviderId", "RunningSince" = @now
            where "SessionServiceId" = @service and "Number" = 2
            """,
            ("now", Factory.Clock.GetUtcNow()), ("service", g.P.Service)));

        Assert.Equal("ex_iep_sessions_running_teacher", refused.ConstraintName);
    }

    /// <summary>Mohamed still holds the session of the other student, and does not read that student any more.</summary>
    [Fact]
    public async Task WhoMayNotRecordAllOfTheGroup_DoesNotStartIt_AndASupervisorDoes()
    {
        using GroupWorld g = await GroupWorldAsync();
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today);
        Guid group = GroupOf(salems);
        await RemoveMemberAsync(g.Huda, g.Other.Id, g.P.MohamedId);

        JsonElement row = Assert.Single(ListIn(await GetAsync(g.Mohamed, MyToday), "rows"));
        Assert.Equal((false, g.Salem), (Is(row, "canStart"), Id(Assert.Single(ListIn(row, "sessions")).GetProperty("student"))));
        Assert.Equal([SessionNotYours], Strings(row, "blockedBy"));
        Assert.Equal(g.Salem, Id(Assert.Single(ListIn(await GetAsync(g.Mohamed, SessionGroupUrl(group)), "sessions")).GetProperty("student")));
        JsonElement refused = await ReadAsync(TryStartGroupAsync(g.Mohamed, group), HttpStatusCode.Forbidden);
        Assert.Equal(SessionNotYours, Text(refused, "code"));
        Assert.All(new[] { g.Other.Id, SessionOf(others) }, id => Assert.DoesNotContain(id.ToString(), refused.GetRawText(), StringComparison.Ordinal));

        await ReadAsync(TryStartGroupAsync(g.Huda, group));
    }

    /// <summary>Rami is on Salem's care team and reads everything of his IEP. The guardian reads his sessions.</summary>
    [Fact]
    public async Task WhoReadsOneStudent_FindsNothingOfTheOther_InAnyAnswer()
    {
        using GroupWorld g = await GroupWorldAsync();
        using HttpClient rami = await StaffAsync(g.P.World.Ahmed, "rami", Teacher, Riyadh);
        await JoinCareTeamAsync(g.P.World.World, "rami@masara.test");
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ReadAsync(TryPutAsync(g.Huda, g.P.Iep, "guardian-view", new { guardianSees = GoalsAndServices.Append("SessionDetailsAndNotes") }));
        await Factory.ExecuteAsync(
            "update students.students set \"FullNameAr\" = 'OTHER-CHILD', \"FullNameEn\" = 'OTHER-CHILD' where \"Id\" = @id", ("id", g.Other.Id));
        (JsonElement salems, JsonElement others) = await GroupedAsync(g, Today, await RoomAsync(g.Huda, "Blue"));
        Guid group = GroupOf(salems);
        await AssertNothingAsync();

        await ReadAsync(TryStartGroupAsync(g.Mohamed, group));
        await AssertNothingAsync();
        await ReadAsync(TrySignSessionAsync(
            g.Mohamed, await SessionOfItemAsync(g.Mohamed, salems), RecordOf(Today, 45, "لعب معنا", null, Score(Own(g.P.Iep, "Counts to ten"), 5))));
        await ReadAsync(TrySignSessionAsync(g.Mohamed, await SessionOfItemAsync(g.Mohamed, others), RecordOf(Today, 45, "OTHER-CHILD", null), finishLater: true));
        await DrainOutboxAsync();
        await AssertNothingAsync();
        JsonElement read = Assert.Single(await ItemsAsync(guardian, $"/api/v1/iep/my-children/{g.Salem}/ieps/{Id(g.P.Iep)}/sessions"));
        Assert.Equal(("Complete", "لعب معنا"), (Text(read, "status"), Text(read, "sessionNote")));

        // Also who holds the session finds the group only where it is said: not in the sessions of the IEP, which others read too.
        foreach (string url in new[] { SessionsUrl(g.P.Iep), $"/api/v1/iep/sessions/{SessionOf(salems)}", $"{IepUrl(Id(g.P.Iep))}/history?pageSize=100", "/api/v1/iep/sessions/mine", NeedingAction })
        {
            Assert.DoesNotContain(group.ToString(), (await GetAsync(g.Mohamed, url)).GetRawText(), StringComparison.Ordinal);
        }

        async Task AssertNothingAsync()
        {
            string iep = IepUrl(Id(g.P.Iep));
            string child = $"/api/v1/iep/my-children/{g.Salem}/ieps";
            string[] urls =
            [
                IepsOf(g.Salem), iep, $"{iep}/history?pageSize=100", SessionsUrl(g.P.Iep), UndatedUrl(g.P.Iep, g.P.Speech), $"/api/v1/iep/sessions/{SessionOf(salems)}",
                $"/api/v1/iep/sessions/{SessionOf(others)}", "/api/v1/iep/sessions/mine", NeedingAction, MyToday, MyWeek, SessionGroupUrl(group), child,
                $"{child}/{Id(g.P.Iep)}/sessions", "/api/v1/notifications/me", ScheduleUrl($"?week={Today}"), ScheduleUrl("/changes"), GroupUrl(salems),
            ];
            foreach (HttpClient client in new[] { rami, guardian })
            {
                foreach (string url in urls)
                {
                    using HttpResponseMessage answer = await client.GetAsync(TestApi.Url(url));
                    AssertHidden(url, await answer.Content.ReadAsStringAsync());
                }

                // Neither do the refusals, and that there is a group is not one of them.
                await AssertRefusedAsync(HttpStatusCode.NotFound, GroupNotFound, client.GetAsync(TestApi.Url(SessionGroupUrl(group))));
                await AssertRefusedAsync(HttpStatusCode.NotFound, GroupNotFound, TryStartGroupAsync(client, group));
                await AssertRefusedAsync(HttpStatusCode.NotFound, GroupNotFound, TryStartGroupAsync(client, Guid.CreateVersion7()));
                using HttpResponseMessage start = await SendVersionedAsync(client, HttpMethod.Post, $"/api/v1/iep/sessions/{SessionOf(salems)}/start", null, null);
                AssertHidden("start", await start.Content.ReadAsStringAsync());
            }
        }

        // The path of a request can be in its refusal, so what the caller sent themselves is left out.
        void AssertHidden(string url, string body)
        {
            foreach (string hidden in new[] { "OTHER-CHILD", OthersIdNumber, g.Other.Id.ToString(), Id(g.Other.Iep).ToString(), SessionOf(others).ToString(), group.ToString() })
            {
                Assert.True(url.Contains(hidden, StringComparison.Ordinal) || !body.Contains(hidden, StringComparison.Ordinal), $"{url} has {hidden}");
            }
        }
    }
}
