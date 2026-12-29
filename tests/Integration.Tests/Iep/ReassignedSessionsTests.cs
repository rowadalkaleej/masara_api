using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 97: the Planned sessions when the service gets another provider, when the provider leaves the care team and when the student moves to
/// another branch. Rami is on the care team too.</summary>
public sealed class ReassignedSessionsTests(ApiFactory factory) : ReschedulingTestBase(factory)
{
    private Task<long> WithRoomAsync() => Factory.ScalarAsync<long>("select count(*) from iep.iep_sessions where \"RoomId\" is not null");

    private Task<long> InDoubtAsync() => Factory.ScalarAsync<long>("select count(*) from iep.iep_sessions where \"HolderInDoubtSince\" is not null");

    [Fact]
    public async Task ANewProvider_GetsThePlannedSessionsToCome_AndTheRestStaysWithTheOldOne()
    {
        using Planned p = await PlannedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 7));
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, Today), (6, NextMonday));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        await SetSessionStatusAsync(p.Speech, 2, "Draft");
        await SetSessionStatusAsync(p.Speech, 3, "Incomplete");
        await SetSessionStatusAsync(p.Speech, 4, "Complete");
        await SetSessionStatusAsync(p.Speech, 5, "NotHeld");

        await ReadAsync(TryProviderAsync(huda, p, rami.Id));

        // The day of the first one has passed.
        Assert.Equal([p.MohamedId, p.MohamedId, p.MohamedId, p.MohamedId, p.MohamedId, rami.Id, rami.Id],
            (await SessionsOfAsync(huda, p.Iep, p.Speech)).Select(s => Id(s.GetProperty("provider"))));
        Assert.Empty(await WaitingAsync(huda));
    }

    [Fact]
    public async Task AMovedSession_KeepsItsDayAndRoom_WhereTheNewProviderHasTime_AndTheOthersNeedRescheduling()
    {
        using Planned p = await PlannedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await SetLengthAsync(p.Huda, 100);
        await PlaceAsync(p.Huda, p.Service, Today, blue);
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue, "High");
        await PlaceAsync(p.Huda, p.Service, Thursday, blue);
        await PlaceAsync(p.Huda, rami.Service, Wednesday);
        await ApproveWeekAsync(p.Huda);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, rami.Id, Thursday);

        await ReadAsync(TryProviderAsync(p.Huda, p, rami.Id));

        // On Wednesday there is time for one of the two: the more important one stays.
        Assert.Equal([$"2@{Wednesday} DayFull", $"4@{Thursday} StaffAbsent"], await WaitingAsync(p.Huda));
        Assert.Equal($"1@{Today} 1@{Wednesday} 2@{Wednesday} 3@{Wednesday} 4@{Thursday}", LineOf(await ScheduleAsync(p.Huda)));
        Assert.All(ItemsOfWeek(await ScheduleAsync(p.Huda)).Where(i => i.GetProperty("sessionServiceId").GetGuid() == p.Service),
            i => Assert.Equal((blue, rami.Id), (Id(i.GetProperty("room")), i.GetProperty("teacherId").GetGuid())));

        // Once his own session is gone there is time for both.
        JsonElement own = ItemsOfWeek(await ScheduleAsync(p.Huda)).Single(i => i.GetProperty("sessionServiceId").GetGuid() == rami.Service);
        await ReadAsync(TryTakeOutAsync(p.Huda, own));
        Assert.Equal([$"4@{Thursday} StaffAbsent"], await WaitingAsync(p.Huda));
    }

    [Fact]
    public async Task InAnApprovedWeek_TheNewProviderIsInTheLog_AndBothTeachersAreToldOnce()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;

        await ReadAsync(TryProviderAsync(p.Huda, p, rami.Id));
        await DrainOutboxAsync();

        Assert.Equal([("TeacherChanged", 1, rami.Id, p.MohamedId), ("TeacherChanged", 2, rami.Id, p.MohamedId)],
            (await ChangesOfWeekAsync(p.Huda)).OrderBy(NumberIn)
                .Select(c => (Text(c, "kind"), NumberIn(c), Id(c.GetProperty("teacher")), Id(c.GetProperty("teacherBefore")))));
        Assert.Single(await ToldAsync(p.Mohamed, ChangedKey));
        Assert.Single(await ToldAsync(ramis, ChangedKey));
    }

    /// <summary>The session is placed first, so there is no time left for the ones that come with the service.</summary>
    [Fact]
    public async Task ANewProvider_AndAPlaceOnTheirDayAtOnce_TheSecondFindsTheFirst()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await SetLengthAsync(p.Huda, 60);

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(
            () => TryPlaceAsync(p.Layla, rami.Service, Wednesday), () => TryProviderAsync(p.Huda, p, rami.Id));

        await ReadAsync(Task.FromResult(answers[0]));
        await ReadAsync(Task.FromResult(answers[1]));
        Assert.Equal([$"1@{Wednesday} DayFull"], await WaitingAsync(p.Huda));
    }

    [Fact]
    public async Task WhoLeavesTheCareTeam_KeepsWhatIsRecorded_AndTheOpenSessionsAreOfferedForReassignment()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        await HoldAsync(p.Mohamed, p.Iep, p.Speech, 3);

        await RemoveMemberAsync(p.Huda, p.World.Student, p.MohamedId);
        await DrainOutboxAsync();

        JsonElement[] items = await ToRescheduleAsync(p.Huda);
        Assert.Equal([$"1@{Wednesday} StaffLeft", $"2@{Thursday} StaffLeft"], await WrittenAsync(items));
        Assert.All(items, i => Assert.Equal(Today, Text(i, "waitingSince")));
        Assert.Equal($"1@{Wednesday} 2@{Thursday} 3:Complete 4", await LineOfAsync(p.Huda, p.Iep, p.Speech));
        await AssertWaitingAsync(reem, ReassignKey, waiting: 1, handled: 0);
        Assert.Empty(await ToldAsync(p.Huda, ReassignKey));

        await ReadAsync(TryProviderAsync(p.Huda, p, rami.Id));
        await DrainOutboxAsync();

        Assert.Empty(await WaitingAsync(p.Huda));
        await AssertWaitingAsync(reem, ReassignKey, waiting: 0, handled: 1);
        Assert.Equal([rami.Id, rami.Id, p.MohamedId, rami.Id], (await SessionsOfAsync(p.Huda, p.Iep, p.Speech)).Select(s => Id(s.GetProperty("provider"))));
    }

    /// <summary>Omar is the Supervisor in Jeddah, and Lina works there.</summary>
    [Fact]
    public async Task AfterAMove_TheNewBranchReassignsThePlannedSessions_WhichHaveNoRoomOfTheOldOne()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await PlaceAsync(p.Huda, p.Service, Thursday, blue);
        await ApproveWeekAsync(p.Huda);
        JsonElement item = ItemWith(await ScheduleAsync(p.Huda), 1);
        HttpClient omar = p.World.Omar;
        using HttpClient lina = await StaffAsync(p.World.Ahmed, "lina", Specialist, Jeddah);

        await MoveBranchAsync(p.World);
        await DeliverMoveAsync(p.World.Student);

        Assert.Equal("Active", Text(await OnlyIepAsync(omar, p.World.Student), "status"));
        Assert.Single(await ToldAsync(omar, "iep.providers_to_set"));
        JsonElement[] items = await ToRescheduleAsync(omar, Jeddah);
        Assert.Equal([$"1@{Wednesday} StaffLeft", $"2@{Thursday} StaffLeft"], await WrittenAsync(items));
        Assert.Equal(0, await WithRoomAsync());

        // Those of the old branch find nothing of it any more.
        Assert.Empty(await WaitingAsync(p.Huda));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, TryChangeAsync(p.Huda, item, Thursday));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.services.not_found", TryPlaceAsync(p.Huda, p.Service, Thursday));
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryPlanAsync(p.Huda, await SessionAsync(omar, item), Thursday));

        Guid linaId = await Factory.UserIdAsync("lina@masara.test");
        await AddMemberAsync(omar, p.World.Student, linaId);
        await ReadAsync(TryProviderAsync(omar, p, linaId));
        Assert.Empty(await WaitingAsync(omar, Jeddah));
        Assert.All(ItemsOfWeek(await ScheduleAsync(omar, branch: Jeddah)), i => Assert.Equal(linaId, i.GetProperty("teacherId").GetGuid()));
    }

    /// <summary>It was no Planned one when its student moved.</summary>
    [Fact]
    public async Task ASessionThatIsPlannedAgainAfterAMove_HasNoRoomOfTheOldBranchEither()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await ApproveWeekAsync(p.Huda);
        JsonElement session = await NumberedAsync(p, 1);
        await ReadAsync(TryNotHeldAsync(p.Mohamed, session));
        await MoveBranchAsync(p.World);
        await DeliverMoveAsync(p.World.Student);

        await ReadAsync(TrySetBackAsync(p.World.Omar, session));

        Assert.True(IsNull(ItemWith(await ScheduleAsync(p.World.Omar, branch: Jeddah), 1), "room"));
        Assert.Equal(0, await WithRoomAsync());
    }

    /// <summary>The end of the IEP had made it Not held, so it was no Planned one either.</summary>
    [Fact]
    public async Task AReopeningAfterAMove_GivesNoSessionTheRoomOfTheOldBranch()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await ApproveWeekAsync(p.Huda);
        await ReadAsync(TryCancelIepAsync(p.Huda, p.Iep));
        await MoveBranchAsync(p.World);
        await DeliverMoveAsync(p.World.Student);
        Assert.Equal(1, await WithRoomAsync());

        await ReadAsync(TryReopenAsync(p.World.Omar, p.Iep, End));

        Assert.Equal(0, await WithRoomAsync());
    }

    /// <summary>A student who moved before a move took the Rooms off. Nothing says which these are, so the Room is left out wherever the session is read, and it goes
    /// with the next change.</summary>
    [Fact]
    public async Task ARoomFromBeforeTheMove_IsShownNowhere_IsInNobodysWay_AndGoesWithTheNextChange()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await ApproveWeekAsync(p.Huda);
        await MoveBranchAsync(p.World);
        await DeliverMoveAsync(p.World.Student);
        await Factory.ExecuteAsync("update iep.iep_sessions set \"RoomId\" = @blue where \"PlannedDate\" is not null", ("blue", blue));
        HttpClient omar = p.World.Omar;

        Assert.True(IsNull(ItemWith(await ScheduleAsync(omar, branch: Jeddah), 1), "room"));
        JsonElement item = Assert.Single(await ToRescheduleAsync(omar, Jeddah));
        await ReadAsync(TryPlanAsync(omar, await SessionAsync(omar, item), Thursday));

        Assert.Equal(0, await WithRoomAsync());
    }

    /// <summary>A session runs in the Room in Riyadh. That is in nobody's way in Jeddah, and the session that is started there has no Room.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASessionThatStartsAfterAMove_TakesNoRoomOfTheOldBranch(bool alreadyHeld)
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await PlaceAsync(p.Huda, p.Service, Today);
        JsonElement other = ItemOfEdit(await PlaceAsync(p.Huda, rami.Service, Today, blue));
        await ApproveWeekAsync(p.Huda);
        JsonElement session = await NumberedAsync(p, 1);
        await MoveBranchAsync(p.World);
        await DeliverMoveAsync(p.World.Student);
        await Factory.ExecuteAsync("update iep.iep_sessions set \"RoomId\" = @blue where \"Id\" = @id", ("blue", blue), ("id", Id(session)));
        await ReadAsync(TryStartAsync(ramis, await SessionAsync(ramis, other)));

        await ReadAsync(alreadyHeld ? TryEnterAsHeldAsync(p.World.Omar, session) : TryStartAsync(p.World.Omar, session));

        // Only the one that runs in it has it.
        Assert.Equal(1, await WithRoomAsync());
    }

    /// <summary>The service got another provider in Jeddah meanwhile, so the approved week there logs that somebody else holds the session.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASessionThatIsPlannedAgainAfterAMove_NamesNoRoomOfTheOldBranchInTheLog(bool notHeld)
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await ApproveWeekAsync(p.Huda);
        JsonElement session = await NumberedAsync(p, 1);
        await ReadAsync(notHeld ? TryNotHeldAsync(p.Mohamed, session) : TryStartAsync(p.Mohamed, session));
        await MoveBranchAsync(p.World);
        await DeliverMoveAsync(p.World.Student);
        HttpClient omar = p.World.Omar;
        (await StaffAsync(p.World.Ahmed, "lina", Specialist, Jeddah)).Dispose();
        Guid lina = await Factory.UserIdAsync("lina@masara.test");
        await AddMemberAsync(omar, p.World.Student, lina);
        await ReadAsync(TryProviderAsync(omar, p, lina));
        await ReadAsync(TryPlaceAsync(omar, p.Service, Thursday, branch: Jeddah));
        await ReadAsync(TryApproveWeekAsync(omar, Wednesday, VersionOf(await ScheduleAsync(omar, Wednesday, Jeddah)), Jeddah));

        await ReadAsync(notHeld ? TrySetBackAsync(omar, session) : TryUndoAsync(omar, session));

        JsonElement line = Assert.Single(await ItemsAsync(omar, ScheduleUrl($"/changes?week={Wednesday}&pageSize=100", Jeddah)));
        Assert.Equal(("TeacherChanged", 1, lina), (Text(line, "kind"), NumberIn(line), Id(line.GetProperty("teacher"))));
        Assert.All(["before", "after"], side => Assert.True(IsNull(line.GetProperty(side), "room")));
        Assert.Equal(0, await WithRoomAsync());
    }

    /// <summary>Its service went to Rami while it was Not held or a Draft. A school day has 60 minutes, so with a session of the other student there is no room for
    /// it.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ASessionThatIsPlannedAgain_AfterTheProviderChanged_KeepsItsDayWhereThereIsRoom_OrIsInTheList(bool notHeld, bool hasRoom)
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await SetLengthAsync(p.Huda, 60);
        if (!hasRoom)
        {
            await PlaceAsync(p.Huda, rami.Service, Wednesday);
        }

        JsonElement session = await NumberedAsync(p, 1);
        await ReadAsync(notHeld ? TryNotHeldAsync(p.Mohamed, session) : TryStartAsync(p.Mohamed, session));
        await ReadAsync(TryProviderAsync(p.Huda, p, rami.Id));
        Assert.Empty(await WaitingAsync(p.Huda));
        int lines = (await ChangesOfWeekAsync(p.Huda)).Length;

        await ReadAsync(notHeld ? TrySetBackAsync(p.Huda, session) : TryUndoAsync(p.Huda, session));
        await DrainOutboxAsync();

        Assert.Equal(hasRoom ? [] : [$"1@{Wednesday} DayFull"], await WaitingAsync(p.Huda));
        JsonElement[] log = await ChangesOfWeekAsync(p.Huda);
        Assert.Equal((lines + 1, "TeacherChanged", 1, rami.Id, p.MohamedId),
            (log.Length, Text(log[0], "kind"), NumberIn(log[0]), Id(log[0].GetProperty("teacher")), Id(log[0].GetProperty("teacherBefore"))));
    }

    [Fact]
    public async Task SettingBack_AndAPlaceOnTheDayOfTheNewProviderAtOnce_TheSecondFindsTheFirst()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await SetLengthAsync(p.Huda, 60);
        JsonElement session = await NumberedAsync(p, 1);
        await ReadAsync(TryNotHeldAsync(p.Mohamed, session));
        await ReadAsync(TryProviderAsync(p.Huda, p, rami.Id));

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(
            () => TryPlaceAsync(p.Layla, rami.Service, Wednesday), () => TrySetBackAsync(p.Huda, session));

        await ReadAsync(Task.FromResult(answers[0]));
        await ReadAsync(Task.FromResult(answers[1]));
        Assert.Equal([$"1@{Wednesday} DayFull"], await WaitingAsync(p.Huda));
    }

    [Fact]
    public async Task WhoIsBackOnTheCareTeamByThen_KeepsTheirSessions_AndNobodyIsTold()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        await DrainOutboxAsync();

        await RemoveMemberAsync(p.Huda, p.World.Student, p.MohamedId);
        await AddMemberAsync(p.Huda, p.World.Student, p.MohamedId);
        await DrainOutboxAsync();

        Assert.Empty(await WaitingAsync(p.Huda));
        Assert.Equal(0, await InDoubtAsync());
        Assert.Empty(await ToldAsync(reem, ReassignKey));
    }

    /// <summary>Another one saves something while the message is on its way, and has the lock of the student: Mohamed is back on the care team, or gets one more
    /// session.</summary>
    [Theory]
    [InlineData("update diagnosis.student_care_team_members set \"RemovedAt\" = null, \"RemovedBy\" = null where \"StudentId\" = @student", 0)]
    [InlineData("update iep.iep_sessions set \"PlannedDate\" = date '2030-01-17' where \"Number\" = 3 and @student is not null", 3)]
    public async Task WhoLeavesTheCareTeam_WhileSomethingElseIsSaved_IsHandledByWhatIsTrueThen(string change, int inDoubt)
    {
        using Planned p = await ApprovedAsync();
        await DrainOutboxAsync();
        await RemoveMemberAsync(p.Huda, p.World.Student, p.MohamedId);

        // The other handler of the module waits for the same lock before this one, and would hide what this one does without it.
        await Factory.ExecuteAsync(
            """
            insert into shared.inbox_messages (event_id, handler_name, processed_utc)
            select (content ->> 'eventId')::uuid, 'Iep.Application.Features.Ieps.ObjectivesLeftToReassignNotification', now()
            from shared.outbox_messages where processed_utc is null and type like 'Diagnosis.Contracts.CareTeamMemberLeft,%'
            """);

        await AfterAnotherChangeAsync(p.World, change, DeliverAsync);

        Assert.Equal(inDoubt, await InDoubtAsync());
    }
}
