using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 97: the week of their child as the guardians read it, their next session, and when they are told of a change. The two days are by the
/// mutable clock: it is Tuesday.</summary>
public sealed class GuardianWeekTests(ApiFactory factory) : ReschedulingTestBase(factory)
{
    private const string NextSessions = "/api/v1/iep/my-children/next-sessions";

    [Fact]
    public async Task TheyReadTheApprovedWeek_ByDay_AndNothingThatIsForTheStaff()
    {
        using Planned p = await PlannedAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ShowSessionsAsync(p);
        await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue, "High");
        await PlaceAsync(p.Huda, p.Service, Thursday);

        // A draft is not there, and nothing says that there is one.
        string none = (await WeekOfAsync(guardian, p)).GetRawText();
        Assert.Empty(DaysIn(await WeekOfAsync(guardian, p)));
        Assert.Empty(await ListAsync(guardian, NextSessions));
        await ApproveWeekAsync(p.Huda);

        JsonElement week = await WeekOfAsync(guardian, p);
        Assert.Equal((LastSunday, Thursday, Today), (Text(week, "startDate"), Text(week, "endDate"), Text(week, "today")));
        Assert.Equal([$"{Wednesday}: Entry SPEECH, 45, Blue", $"{Thursday}: Entry SPEECH, 45, "], DaysIn(week));

        // Exactly these fields: no order, no priority, no group, no id of anybody and no clock time.
        JsonElement session = week.GetProperty("days")[0].GetProperty("sessions")[0];
        Assert.Equal(["minutes", "movedFrom", "room", "service", "teacher"], NamesOf(session));
        Assert.Equal(["fullName", "fullNameEn"], NamesOf(session.GetProperty("teacher")));
        Assert.Equal(["date", "sessions"], NamesOf(week.GetProperty("days")[0]));
        Assert.Equal(["days", "endDate", "startDate", "today"], NamesOf(week));

        // Next week is planned and not approved.
        await PlanAsync(p.Huda, p.Iep, p.Speech, (3, NextMonday));
        Assert.Empty(DaysIn(await WeekOfAsync(guardian, p, NextMonday)));

        // Without the sessions of the IEP there is no week, and it reads as before the approval.
        await ShowSessionsAsync(p, shown: false);
        Assert.Equal(none, (await WeekOfAsync(guardian, p)).GetRawText());
        Assert.Empty(await ListAsync(guardian, NextSessions));
    }

    [Fact]
    public async Task OnlyTheGuardianOfTheChild_ReadsIt()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        await RegisterAsync(p.World.Ahmed, Riyadh, "1800000002");
        using HttpClient other = await GuardianAsync("0580000002");

        foreach (HttpClient stranger in new[] { other, p.Huda, p.Mohamed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, stranger.GetAsync(TestApi.Url(WeekUrl(p))));
            Assert.Empty(await ListAsync(stranger, NextSessions));
        }
    }

    [Fact]
    public async Task ASessionThatWasMoved_SaysFromWhichDay_AndOneThatIsHiddenOrNotHeldIsNotThere()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement item = ItemWith(await ScheduleAsync(p.Huda), 1);

        await ReadAsync(TryChangeAsync(p.Huda, item, Today));
        Assert.Equal([(Today, Wednesday), (Thursday, null)], MovesIn(await WeekOfAsync(guardian, p)));

        // Back on its first day it was not moved.
        await ReadAsync(TryChangeAsync(p.Huda, item, Wednesday));
        Assert.Equal([(Wednesday, null), (Thursday, null)], MovesIn(await WeekOfAsync(guardian, p)));

        await ReadAsync(TryNotHeldAsync(p.Mohamed, await NumberedAsync(p, 1)));
        await ReadAsync(TryHideSessionAsync(p.Huda, await NumberedAsync(p, 2), true));
        Assert.Empty(DaysIn(await WeekOfAsync(guardian, p)));
    }

    [Fact]
    public async Task TheNextSession_IsTheFirstOfThisWeekThatIsStillPlanned()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        JsonElement next = Assert.Single(await ListAsync(guardian, NextSessions));
        Assert.Equal((p.World.Student, Wednesday, "Entry SPEECH"),
            (next.GetProperty("studentId").GetGuid(), Text(next, "day"), Text(next.GetProperty("service"), "en")));

        await ReadAsync(TryNotHeldAsync(p.Mohamed, await NumberedAsync(p, 1)));
        Assert.Equal(Thursday, Text(Assert.Single(await ListAsync(guardian, NextSessions)), "day"));

        // From Friday on it is another week.
        MoveToDate("2030-01-18", 8);
        using HttpClient friday = await GuardianAsync(SalemsPhone);
        Assert.Empty(await ListAsync(friday, NextSessions));
    }

    /// <summary>Mohamed is absent on Wednesday. The wait is no news, and the decision is.</summary>
    [Fact]
    public async Task WhileASessionNeedsRescheduling_TheyDoNotSeeIt_AndTheyAreToldOfTheDecision()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await DrainOutboxAsync();

        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);

        Assert.Equal([(Thursday, null)], MovesIn(await WeekOfAsync(guardian, p)));
        Assert.Equal(Thursday, Text(Assert.Single(await ListAsync(guardian, NextSessions)), "day"));
        Assert.Empty(await ToldNowAsync(guardian, WeekChangedKey));

        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 1), Today));

        Assert.Equal([(Today, Wednesday), (Thursday, null)], MovesIn(await WeekOfAsync(guardian, p)));
        Assert.Equal(Today, Text(Assert.Single(await ListAsync(guardian, NextSessions)), "day"));
        Assert.Equal(WeekLink(p, LastSunday), Text(Assert.Single(await ToldNowAsync(guardian, WeekChangedKey)), "link"));
    }

    /// <summary>Both sessions are in the coming two days, and go to Rami with their service.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task OfAnotherProvider_TheyAreToldOnceForTheWeek_AndNotOfSessionsThatWaitFromThenOn(bool isAbsent, int told)
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        if (isAbsent)
        {
            await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, rami.Id, Wednesday, Thursday);
        }

        await ReadAsync(TryProviderAsync(p.Huda, p, rami.Id));

        Assert.Equal(told, (await ToldNowAsync(guardian, WeekChangedKey)).Length);
        Assert.Equal(isAbsent ? 0 : 2, MovesIn(await WeekOfAsync(guardian, p)).Length);

        // It is one message by itself, and not because the first one is unread.
        Assert.Equal(1, await Factory.ScalarAsync<long>(
            "select count(*) from shared.outbox_messages where type like 'Iep.Contracts.Schedules.StudentWeekChanged,%'"));
    }

    [Fact]
    public async Task ASubstitute_AndASessionThatIsSetBack_AreNewsToo()
    {
        using Planned p = await ApprovedAsync();
        (HttpClient Client, Guid Id, Guid Service) rami = await RamiWithAnotherStudentAsync(p);
        using HttpClient ramis = rami.Client;
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        await ReadAsync(TrySubstituteAsync(p.Huda, await NumberedAsync(p, 1), rami.Id));
        Assert.Single(await ToldNowAsync(guardian, WeekChangedKey));
        await ReadAllAsync(guardian);

        await ReadAsync(TryNotHeldAsync(p.Huda, await NumberedAsync(p, 2)));
        Assert.Single(await ToldNowAsync(guardian, WeekChangedKey));
        JsonElement off = Assert.Single(await ToldNowAsync(guardian, OffDayKey));
        Assert.Contains(Thursday, Text(off, "bodyAr"), StringComparison.Ordinal);

        await ReadAsync(TrySetBackAsync(p.Huda, await NumberedAsync(p, 2)));
        Assert.Equal(2, (await ToldNowAsync(guardian, WeekChangedKey)).Length);
    }

    /// <summary>The next week has a draft. They know the day that the session had, and nothing says where it is.</summary>
    [Fact]
    public async Task IntoADraftWeek_TheyAreToldThatItIsNoLongerOnThatDay()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await PlaceAsync(p.Huda, p.Service, NextMonday);

        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 1), NextSunday));

        JsonElement told = Assert.Single(await ToldNowAsync(guardian, OffDayKey));
        Assert.Equal(WeekLink(p, Wednesday), Text(told, "link"));
        Assert.All(["bodyAr", "bodyEn"], b => Assert.Contains(Wednesday, Text(told, b), StringComparison.Ordinal));
        Assert.DoesNotContain(NextSunday, told.GetRawText(), StringComparison.Ordinal);
        Assert.Empty(await ToldNowAsync(guardian, WeekChangedKey));
        Assert.Equal([(Thursday, null)], MovesIn(await WeekOfAsync(guardian, p)));
    }

    [Fact]
    public async Task FromADraftWeek_TheyAreToldOfTheNewDay_AndNotOfTheOneBefore()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await PlanAsync(p.Huda, p.Iep, p.Speech, (3, NextMonday));

        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 3), Today));

        Assert.Equal(WeekLink(p, LastSunday), Text(Assert.Single(await ToldNowAsync(guardian, WeekChangedKey)), "link"));
        Assert.Equal([(Today, null), (Wednesday, null), (Thursday, null)], MovesIn(await WeekOfAsync(guardian, p)));
    }

    /// <summary>Both weeks are approved.</summary>
    [Fact]
    public async Task FromAFarWeekToANearOne_AndBack_TheyAreToldOfTheWeekInWhichItIsNow()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await PlaceAsync(p.Huda, p.Service, NextMonday);
        await ApproveWeekAsync(p.Huda, NextMonday);

        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 3), Today));
        Assert.Equal(WeekLink(p, LastSunday), Text(Assert.Single(await ToldNowAsync(guardian, WeekChangedKey)), "link"));
        Assert.Contains((Today, NextMonday), MovesIn(await WeekOfAsync(guardian, p)));

        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 3), NextThursday));
        Assert.Equal([WeekLink(p, LastSunday), WeekLink(p, NextSunday)],
            (await ToldNowAsync(guardian, WeekChangedKey)).Select(t => Text(t, "link")).Order(StringComparer.Ordinal));
        Assert.Empty(await ToldAsync(guardian, OffDayKey));
    }

    /// <summary>This week is no approved one, and the next one is far.</summary>
    [Fact]
    public async Task ACloseDayOfADraft_IsNoReasonToTellThem()
    {
        using Planned p = await PlannedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await PlaceAsync(p.Huda, p.Service, NextMonday);
        await ApproveWeekAsync(p.Huda, NextMonday);
        await PlanAsync(p.Huda, p.Iep, p.Speech, (2, Wednesday));

        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 2), NextThursday));

        Assert.Empty(await ToldNowAsync(guardian, WeekChangedKey));
        Assert.Empty(await ToldNowAsync(guardian, OffDayKey));
        Assert.Contains((NextThursday, null), MovesIn(await WeekOfAsync(guardian, p, NextMonday)));
    }

    /// <summary>However many children there are, it is the same number of queries.</summary>
    [Fact]
    public async Task TheNextSessionsOfAllChildren_AreReadAtOnce()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ListAsync(guardian, NextSessions);
        using QueryCounter queries = new();
        Assert.Single(await ListAsync(guardian, NextSessions));
        int forOne = queries.Count;

        await SiblingAsync(p);
        await ListAsync(guardian, NextSessions);
        queries.Reset();

        Assert.Equal(2, (await ListAsync(guardian, NextSessions)).Length);
        Assert.Equal(forOne, queries.Count);
    }

    /// <summary>Thursday is the second day from now, and the Sunday after it is not close.</summary>
    [Fact]
    public async Task TheyAreTold_InTheApp_WhenASessionOfTheComingTwoDaysChanges_AndOfNoneFurtherAhead()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await PlaceAsync(p.Huda, p.Service, NextMonday);
        await ApproveWeekAsync(p.Huda, NextMonday);
        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 3), NextThursday));
        await ReadAsync(TryChangeAsync(p.Huda, ItemWith(await ScheduleAsync(p.Huda), 2), Thursday, priority: "High"));
        Assert.Empty(await ToldOfWeekAsync());

        // The new day is far, and the old one was close.
        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 2), NextSunday));

        JsonElement told = Assert.Single(await ToldOfWeekAsync());
        Assert.Equal(WeekLink(p, NextSunday), Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        Assert.Equal(0, await Factory.ScalarAsync<long>(
            """
            select count(*) from notifications.deliveries d join notifications.notifications n on n."Id" = d."NotificationId"
            where n."TemplateKey" = 'iep.week_changed' and d."Channel" <> 1
            """));

        await ReadAllAsync(guardian);

        // Seven days later the Thursday of the next week is close.
        MoveToDate("2030-01-22", 8);
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryPlanAsync(huda, await NumberedLaterAsync(huda, p, 3), "2030-01-23"));
        using HttpClient later = await GuardianAsync(SalemsPhone);
        Assert.Equal(2, (await ToldNowAsync(later, WeekChangedKey)).Length);

        Task<JsonElement[]> ToldOfWeekAsync() => ToldNowAsync(guardian, WeekChangedKey);
    }

    [Fact]
    public async Task TheyAreNotTold_WhileTheyAreNotShownTheSessions_NorOfAWeekThatIsNotApproved()
    {
        using Planned p = await PlannedAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ShowSessionsAsync(p);
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, Wednesday));
        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 1), Thursday));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(guardian, WeekChangedKey));

        await ApproveWeekAsync(p.Huda);
        await ShowSessionsAsync(p, shown: false);
        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 1), Wednesday));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(guardian, WeekChangedKey));
    }

    /// <summary>The guardians sign in all the same: they have another child at the school. What changes meanwhile they read once it is lifted, and nobody tells them of
    /// it then.</summary>
    [Fact]
    public async Task WhileTheChildIsSuspended_TheirWeekIsNowhere_AndNobodyIsTold()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        await Suspending.AddBrotherAsync(p.World.Ahmed, Riyadh, p.World.Student, "1800000019");
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await Suspending.SuspendAsync(p.World.Ahmed, p.World.Student);

        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, guardian.GetAsync(TestApi.Url(WeekUrl(p))));
        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 1), Today));
        await ReadAsync(TryNotHeldAsync(p.Mohamed, await NumberedAsync(p, 2)));
        await DrainOutboxAsync();

        await Suspending.LiftAsync(p.World.Ahmed, p.World.Student);
        Assert.Empty(await ToldNowAsync(guardian, WeekChangedKey));
        Assert.Empty(await ToldNowAsync(guardian, OffDayKey));
        Assert.Equal([(Today, Wednesday)], MovesIn(await WeekOfAsync(guardian, p)));

        // From then on they are told as before, and in another suspension that is hidden too.
        await ReadAsync(TryPlanAsync(p.Huda, await NumberedAsync(p, 1), Thursday));
        Assert.Single(await ToldNowAsync(guardian, WeekChangedKey));
        await Suspending.SuspendAsync(p.World.Ahmed, p.World.Student);
        Assert.Empty(await ToldNowAsync(guardian, WeekChangedKey));
    }

    [Fact]
    public async Task TheNextSessionOfASuspendedChild_IsLeftOut_AndThatOfTheOtherChildStays()
    {
        using Planned p = await ApprovedAsync();
        await ShowSessionsAsync(p);
        Guid sibling = await SiblingAsync(p);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        await Suspending.SuspendAsync(p.World.Ahmed, p.World.Student);
        Assert.Equal([sibling], await ChildrenWithOneAsync());

        await Suspending.LiftAsync(p.World.Ahmed, p.World.Student);
        Assert.Equal(new[] { p.World.Student, sibling }.Order(), (await ChildrenWithOneAsync()).Order());

        async Task<Guid[]> ChildrenWithOneAsync() => [.. (await ListAsync(guardian, NextSessions)).Select(s => s.GetProperty("studentId").GetGuid())];
    }

    /// <summary>Another child of the same guardians, with a copy of the IEP and its sessions.</summary>
    private async Task<Guid> SiblingAsync(Planned p)
    {
        (Guid sibling, _, _) = await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await Factory.ExecuteAsync(
            """
            insert into students.student_guardians select r.* from students.student_guardians g,
                jsonb_populate_record(g, jsonb_build_object('Id', gen_random_uuid()::text, 'StudentId', @sibling::text, 'IsPrimary', false)) r where g."StudentId" = @student
            """,
            ("sibling", sibling), ("student", p.World.Student));
        return sibling;
    }

    private static string WeekUrl(Planned p, string? week = null) =>
        $"/api/v1/iep/my-children/{p.World.Student}/week{(week is null ? "" : $"?week={week}")}";

    private static string WeekLink(Planned p, string day) => $"/my-children/{p.World.Student}/week?week={day}";

    private async Task<JsonElement[]> ToldNowAsync(HttpClient guardian, string key)
    {
        await DrainOutboxAsync();
        return await ToldAsync(guardian, key);
    }

    private static Task ReadAllAsync(HttpClient guardian) =>
        SendAsync(guardian, HttpMethod.Post, "/api/v1/notifications/me/read-all", null, HttpStatusCode.NoContent);

    /// <summary>The day of each session, of which there is one a day, and the one that it was moved from.</summary>
    private static (string?, string?)[] MovesIn(JsonElement week) => [.. week.GetProperty("days").EnumerateArray()
        .Select(d => (Text(d, "date"), Text(Assert.Single(d.GetProperty("sessions").EnumerateArray().ToArray()), "movedFrom")))];

    private static Task<JsonElement> WeekOfAsync(HttpClient guardian, Planned p, string? week = null) => GetAsync(guardian, WeekUrl(p, week));

    private static async Task<JsonElement> NumberedLaterAsync(HttpClient client, Planned p, int number) =>
        (await SessionsOfAsync(client, p.Iep, p.Speech)).Single(s => NumberIn(s) == number);

    private static string[] NamesOf(JsonElement of) => [.. of.EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal)];

    /// <summary>"2030-01-16: Entry SPEECH, 45, Blue".</summary>
    private static string[] DaysIn(JsonElement week) =>
    [
        .. week.GetProperty("days").EnumerateArray().Select(d => $"{Text(d, "date")}: " + string.Join("; ", d.GetProperty("sessions").EnumerateArray()
            .Select(s => $"{Text(s.GetProperty("service"), "en")}, {Number(s, "minutes")}, {Text(s, "room")}"))),
    ];
}
