using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 97: what a Supervisor does with a session that needs rescheduling. Mohamed is absent on Wednesday, and Rami is on the care
/// team.</summary>
public sealed class ReschedulingDecisionTests(ApiFactory factory) : ReschedulingTestBase(factory)
{
    private const string NotOnCareTeam = "iep.sessions.substitute_not_on_care_team";
    private const string MohamedsName = "Mohamed Al-Otaibi";

    /// <summary>It comes before the other one by name.</summary>
    private const string AdamsName = "Adam";

    [Fact]
    public async Task ASubstituteFromTheCareTeam_TakesItOverOnTheSameDay_AndItLeavesTheList()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        (await StaffAsync(p.World.Ahmed, "outsider", Teacher, Riyadh)).Dispose();
        Guid outsider = await Factory.UserIdAsync("outsider@masara.test");
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        JsonElement item = Assert.Single(await ToRescheduleAsync(p.Huda));

        JsonElement choice = await ChoiceAsync(p.Huda, item);
        JsonElement offered = Assert.Single(choice.GetProperty("teachers").EnumerateArray().ToArray());
        Assert.Equal((rami.Id, false, true), (Id(offered.GetProperty("person")), Is(offered, "isProvider"), IsNull(offered, "refusal")));

        // On another day it stays with Mohamed, so nobody is asked who holds it.
        Assert.Empty(choice.GetProperty("holders").EnumerateArray());
        Assert.Equal(p.MohamedId, choice.GetProperty("holderId").GetGuid());
        JsonElement session = await SessionAsync(p.Huda, item);
        await AssertRefusedAsync(NotOnCareTeam, TrySubstituteAsync(p.Huda, session, outsider));
        Assert.Single(await WaitingAsync(p.Huda));

        JsonElement set = await ReadAsync(TrySubstituteAsync(p.Huda, session, rami.Id, Version(item)));

        Assert.Equal((Wednesday, rami.Id), (Text(set, "plannedDate"), Id(set.GetProperty("substitute"))));
        Assert.Empty(await WaitingAsync(p.Huda));
    }

    /// <summary>Adam is on the care team too, and comes before Mohamed by name.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheSubstituteLeftOrIsAbsent_TheProviderIsOfferedFirst_AndTakesItBack(bool left)
    {
        using Planned p = await ApprovedAsync();
        (JsonElement item, Guid rami, _) = await HeldByRamiAsync(p, left);

        JsonElement[] teachers = TeachersIn(await ChoiceAsync(p.Huda, item));
        Assert.Equal([(MohamedsName, true, true), (AdamsName, false, true)],
            teachers.Select(t => (NameOf(t.GetProperty("person"))!, Is(t, "isProvider"), IsNull(t, "refusal"))));
        JsonElement set = await ReadAsync(TrySubstituteAsync(p.Huda, await SessionAsync(p.Huda, item), null, Version(item)));

        Assert.True(IsNull(set, "substitute"));
        Assert.Empty(await WaitingAsync(p.Huda));
        JsonElement line = (await ChangesOfWeekAsync(p.Huda))[0];
        Assert.Equal((p.MohamedId, rami), (Id(line.GetProperty("teacher")), Id(line.GetProperty("teacherBefore"))));
    }

    [Fact]
    public async Task AProviderWhoCannotOnThatDay_IsNotBeforeTheOthers()
    {
        using Planned p = await ApprovedAsync();
        (JsonElement item, _, _) = await HeldByRamiAsync(p, left: true);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);

        JsonElement[] teachers = TeachersIn(await ChoiceAsync(p.Huda, item));
        Assert.Equal([(AdamsName, true), (MohamedsName, false)], teachers.Select(t => (NameOf(t.GetProperty("person"))!, IsNull(t, "refusal"))));
        Assert.Equal(TeacherAbsent, Text(teachers[1].GetProperty("refusal"), "code"));
    }

    [Fact]
    public async Task WhenTheSubstituteLeft_AnotherDayAsksWhoHoldsIt()
    {
        using Planned p = await ApprovedAsync();
        (JsonElement item, Guid rami, Guid adam) = await HeldByRamiAsync(p, left: true);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, adam, Today);

        // The provider is the first one, and the days are for them until another one is chosen.
        JsonElement choice = await ChoiceAsync(p.Huda, item);
        Assert.Equal([p.MohamedId, adam], choice.GetProperty("holders").EnumerateArray().Select(Id));
        Assert.Equal((p.MohamedId, Today), (choice.GetProperty("holderId").GetGuid(), Text(choice, "suggestedDay")));
        JsonElement adams = await GetAsync(p.Huda, $"{ChoiceUrl(item)}?holderId={adam}");
        JsonElement today = adams.GetProperty("days").EnumerateArray().Single(d => Text(d, "date") == Today);
        Assert.Equal((adam, TeacherAbsent), (adams.GetProperty("holderId").GetGuid(), Text(today.GetProperty("refusal"), "code")));

        // On Wednesday and Thursday the student has the service already.
        Assert.True(IsNull(adams, "suggestedDay"));

        await AssertRefusedAsync(TeacherAbsent, TryPlanWithAsync(p.Huda, item, Today, adam));
        await AssertRefusedAsync(NotOnCareTeam, TryPlanWithAsync(p.Huda, item, Today, rami));
        await AssertRefusedAsync(NotOnCareTeam, p.Huda.GetAsync(TestApi.Url($"{ChoiceUrl(item)}?holderId={rami}")));
        await ReadAsync(TryPlanWithAsync(p.Huda, item, NextMonday, adam));

        JsonElement session = await SessionAsync(p.Huda, item);
        Assert.Equal((NextMonday, adam), (Text(session, "plannedDate"), Id(session.GetProperty("substitute"))));
        Assert.Empty(await WaitingAsync(p.Huda));
        Assert.Contains(("substitute", "rami", AdamsName), (await HistoryAsync(p.Huda, p.Iep)).SelectMany(ChangesOf));
    }

    [Fact]
    public async Task WhenTheSubstituteLeft_AnotherDayCanBeWithTheProvider()
    {
        using Planned p = await ApprovedAsync();
        (JsonElement item, _, _) = await HeldByRamiAsync(p, left: true);

        await ReadAsync(TryPlanWithAsync(p.Huda, item, Today, p.MohamedId));

        Assert.True(IsNull(await SessionAsync(p.Huda, item), "substitute"));
        Assert.Empty(await WaitingAsync(p.Huda));
    }

    /// <summary>One who is absent or has no time that day is shown with the reason, and refused with it.</summary>
    [Fact]
    public async Task ASubstitute_NeedsTimeOnThatDay()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await SetLengthAsync(p.Huda, 60);
        await PlaceAsync(p.Huda, rami.Service, Thursday);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday, Thursday);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, rami.Id, Wednesday);
        JsonElement[] items = await ToRescheduleAsync(p.Huda);

        Assert.Equal([(1, TeacherAbsent), (2, TeacherFull)], await Task.WhenAll(items.Select(async i => (await NumberOfAsync(i), await RefusalAsync(i)))));
        await AssertRefusedAsync(TeacherAbsent, TrySubstituteAsync(p.Huda, await SessionAsync(p.Huda, items[0]), rami.Id));
        await AssertRefusedAsync(TeacherFull, TrySubstituteAsync(p.Huda, await SessionAsync(p.Huda, items[1]), rami.Id));

        async Task<string?> RefusalAsync(JsonElement item) =>
            Text(TeachersIn(await ChoiceAsync(p.Huda, item))[0].GetProperty("refusal"), "code");
    }

    [Fact]
    public async Task AnotherDay_ObeysThePlanningChecks_AndCanBeInAnotherWeek()
    {
        using Planned p = await ApprovedAsync();
        await SetLengthAsync(p.Huda, 60);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, NextSunday);
        JsonElement item = Assert.Single(await ToRescheduleAsync(p.Huda));
        JsonElement session = await SessionAsync(p.Huda, item);

        // Nobody can stand in on a Day off. Today is free, and Thursday has a session already.
        JsonElement choice = await ChoiceAsync(p.Huda, item);
        Assert.Empty(TeachersIn(choice));
        Assert.Equal(Today, Text(choice, "suggestedDay"));
        Assert.Equal([DayPast, DayPast, "free", "iep.sessions.day_off", TeacherFull], RefusalsIn(choice));
        await AssertRefusedAsync(TeacherFull, TryPlanAsync(p.Huda, session, Thursday));

        JsonElement next = await ChoiceAsync(p.Huda, item, NextMonday);
        Assert.Equal((NextSunday, NextMonday), (Text(next, "startDate"), Text(next, "suggestedDay")));
        Assert.Equal([TeacherAbsent, "free", "free", "free", "free"], RefusalsIn(next));
        await AssertRefusedAsync(TeacherAbsent, TryPlanAsync(p.Huda, session, NextSunday));
        Assert.Single(await WaitingAsync(p.Huda));

        await ReadAsync(TryPlanAsync(p.Huda, session, NextMonday, Version(item)));
        Assert.Empty(await WaitingAsync(p.Huda));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, p.Huda.GetAsync(TestApi.Url(ChoiceUrl(item))));

        static string[] RefusalsIn(JsonElement choice) =>
            [.. choice.GetProperty("days").EnumerateArray().Select(d => IsNull(d, "refusal") ? "free" : Text(d.GetProperty("refusal"), "code")!)];
    }

    [Fact]
    public async Task MarkedAsNotHeld_ItLeavesTheList_AndStillCountsInTheTotal()
    {
        using Planned p = await ApprovedAsync();
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        JsonElement item = Assert.Single(await ToRescheduleAsync(p.Huda));

        await ReadAsync(TryNotHeldAsync(p.Huda, await SessionAsync(p.Huda, item), "StaffAbsent", version: Version(item)));

        Assert.Empty(await WaitingAsync(p.Huda));
        Assert.Equal($"1@{Wednesday}:NotHeld 2@{Thursday} 3 4", await LineOfAsync(p.Huda, p.Iep, p.Speech));
    }

    [Fact]
    public async Task OfTwoWhoDecideAtOnce_TheSecondIsRefused()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        JsonElement item = Assert.Single(await ToRescheduleAsync(p.Huda));
        JsonElement session = await SessionAsync(p.Huda, item);

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(
            () => TrySubstituteAsync(p.Huda, session, rami.Id, Version(item)), () => TryPlanAsync(p.Layla, session, NextMonday, Version(item)));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(answers[1]));
        Assert.Equal(Wednesday, Text(await SessionAsync(p.Huda, item), "plannedDate"));
    }

    /// <summary>Two Supervisors give the last minutes of Rami's day away. Both take the lock of the branch.</summary>
    [Fact]
    public async Task OfTwoWhoTakeTheLastTimeOfASubstitute_OneIsRefused()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await SetLengthAsync(p.Huda, 60);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        JsonElement session = await SessionAsync(p.Huda, Assert.Single(await ToRescheduleAsync(p.Huda)));

        HttpResponseMessage[] answers = await InTurnInTheBranchAsync(
            () => TryPlaceAsync(p.Layla, rami.Service, Wednesday), () => TrySubstituteAsync(p.Huda, session, rami.Id));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(TeacherFull, Task.FromResult(answers[1]));
    }

    [Fact]
    public async Task InAnApprovedWeek_ASubstituteIsInTheLog_AndBothTeachersAreTold()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        JsonElement session = await NumberedAsync(p, 1);

        await ReadAsync(TrySubstituteAsync(p.Huda, session, rami.Id));
        await DrainOutboxAsync();

        JsonElement line = Assert.Single(await ChangesOfWeekAsync(p.Huda));
        Assert.Equal(("TeacherChanged", 1, rami.Id, p.MohamedId),
            (Text(line, "kind"), NumberIn(line), Id(line.GetProperty("teacher")), Id(line.GetProperty("teacherBefore"))));
        Assert.Equal((Wednesday, Wednesday), (Text(line.GetProperty("before"), "day"), Text(line.GetProperty("after"), "day")));
        Assert.Single(await ToldAsync(p.Mohamed, ChangedKey));
        Assert.Single(await ToldAsync(ramis, ChangedKey));

        // Taken off again it is one more line. In a week that nobody approved there is no log.
        await ReadAsync(TrySubstituteAsync(p.Huda, session, null));
        Assert.Equal((p.MohamedId, rami.Id), TeachersOf((await ChangesOfWeekAsync(p.Huda))[0]));
        await PlanAsync(p.Huda, p.Iep, p.Speech, (3, NextMonday));
        await ReadAsync(TrySubstituteAsync(p.Huda, await NumberedAsync(p, 3), rami.Id));
        Assert.Empty(await ChangesOfWeekAsync(p.Huda, NextMonday));

        static (Guid, Guid) TeachersOf(JsonElement line) => (Id(line.GetProperty("teacher")), Id(line.GetProperty("teacherBefore")));
    }

    private static JsonElement[] TeachersIn(JsonElement choice) => [.. choice.GetProperty("teachers").EnumerateArray()];

    /// <summary>Rami stands in on Wednesday, and then he leaves the care team or is absent. Adam is on it as well.</summary>
    private async Task<(JsonElement Item, Guid Rami, Guid Adam)> HeldByRamiAsync(Planned p, bool left)
    {
        (HttpClient client, Guid rami, _) = await RamiWithAnotherStudentAsync(p);
        client.Dispose();
        (await StaffAsync(p.World.Ahmed, AdamsName, Teacher, Riyadh)).Dispose();
        Guid adam = await JoinCareTeamAsync(p.World.World, $"{AdamsName}@masara.test");
        await ReadAsync(TrySubstituteAsync(p.Huda, await NumberedAsync(p, 1), rami));
        await (left ? RemoveMemberAsync(p.Huda, p.World.Student, rami) : SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, rami, Wednesday));
        return (Assert.Single(await ToRescheduleAsync(p.Huda)), rami, adam);
    }
}
