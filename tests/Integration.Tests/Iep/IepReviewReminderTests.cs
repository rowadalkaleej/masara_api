using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 84: the reminder that an Active IEP can be reviewed, 14 days before the end of each term. The tests move the clock.
/// The second term ends on 28 March 2030 and the third on 20 June, unless a test says otherwise. Huda and Reem are the Supervisors in
/// Riyadh.</summary>
public sealed class IepReviewReminderTests(ApiFactory factory) : IepReviewTestBase(factory)
{
    private const string ReminderKey = "iep.review_reminder";
    private const string RemindersJob = "iep.review-reminders";

    [Fact]
    public async Task FourteenDaysBeforeEachTermEnds_TheSupervisorsAreRemindedOnce_AndTheIepNeverSaysThatNobodyReviewedIt()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ActiveInTheYearAsync(w, "2030-08-30");

        await RunOnAsync("2030-03-13", 23);
        await AssertToldAsync(waiting: 0, handled: 0);

        // 01:00 in Riyadh, when it is still the 13th in UTC.
        await RunOnAsync("2030-03-14", 1);
        await RunJobAsync(RemindersJob);
        await AssertToldAsync(waiting: 1, handled: 0);
        JsonElement told = Assert.Single(await ToldLaterAsync("reem", Riyadh, ReminderKey));
        Assert.Equal(IepLink(iep), Text(told, "link"));
        Assert.All(["bodyAr", "bodyEn"], b => Assert.Contains("2030-03-28", Text(told, b), StringComparison.Ordinal));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        Assert.Empty(await ToldLaterAsync("omar", Jeddah, ReminderKey));
        Assert.Empty(await ToldLaterAsync("layla", null, ReminderKey));
        using (HttpClient mohamed = await MohamedAsync())
        {
            Assert.Empty(await ToldAsync(mohamed, ReminderKey));
        }

        // The term ends without a review: nobody is told again, and the IEP reads as it did before.
        await RunOnAsync("2030-03-28", 23);
        await RunOnAsync("2030-04-02", 10);
        await AssertToldAsync(waiting: 1, handled: 0);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            Assert.Equal(iep.GetRawText(), (await OnlyIepAsync(huda, w.Student)).GetRawText());
        }

        // The next term has a reminder of its own, which takes the place of the first.
        await RunOnAsync("2030-06-06", 10);
        await AssertToldAsync(waiting: 1, handled: 1);
    }

    [Theory]
    [InlineData("2030-03-20", 1)]
    [InlineData("2030-03-28", 1)] // the last day of the term
    [InlineData("2030-03-29", 0)]
    public async Task AnIepThatIsActivatedInTheseDays_IsRemindedOfToo_WhileTheTermRuns(string date, int told)
    {
        MoveToDate(date, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await SchoolYearAsync(w);

        // Not of a Draft.
        await RunJobAsync(RemindersJob);
        Assert.Empty(await ToldAsync(w.Huda, ReminderKey));

        await ReadAsync(TryActivateAsync(w.Huda, iep));
        await RunJobAsync(RemindersJob);

        Assert.Equal(told, (await ToldAsync(w.Huda, ReminderKey)).Length);
    }

    [Fact]
    public async Task ATermWhoseEndIsMoved_IsRemindedOfByItsNewDate_AndNeverTwice()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ActiveInTheYearAsync(w, "2030-08-30");
        Guid term = await Factory.ScalarAsync<Guid>("select \"Id\" from education.academic_terms where \"NameEn\" = 'T2'");

        // Later, before anybody was reminded.
        await MoveTermAsync("2030-04-04");
        await RunOnAsync("2030-03-14", 10);
        await AssertToldAsync(waiting: 0, handled: 0);
        await RunOnAsync("2030-03-21", 10);
        await AssertToldAsync(waiting: 1, handled: 0);

        // Earlier and later again, after they were.
        await MoveTermAsync("2030-03-28");
        await RunOnAsync("2030-03-22", 10);
        await MoveTermAsync("2030-04-06");
        await RunOnAsync("2030-03-23", 10);
        await AssertToldAsync(waiting: 1, handled: 0);

        async Task MoveTermAsync(string endDate)
        {
            using HttpClient ahmed = await AhmedAsync();
            await ReadAsync(SendVersionedAsync(ahmed, HttpMethod.Put, $"/api/v1/education/terms/{term}",
                new { kind = "Regular", nameAr = "T2", nameEn = "T2", startDate = "2030-01-05", endDate, sequence = 2 }, null));
        }
    }

    [Fact]
    public async Task ASupervisorDismissesIt_ForThemselves_AndItDoesNotComeBackForThatTerm()
    {
        MoveToDate("2030-03-14", 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ActiveInTheYearAsync(w, "2030-08-30");
        await RunJobAsync(RemindersJob);

        JsonElement told = Assert.Single(await ToldAsync(w.Huda, ReminderKey));
        await SendAsync(w.Huda, HttpMethod.Post, $"/api/v1/notifications/me/{Id(told)}/read", null, HttpStatusCode.NoContent);

        await RunOnAsync("2030-03-20", 10);
        using HttpClient huda = await LaterAsync("huda");
        Assert.False(IsNull(Assert.Single(await ToldAsync(huda, ReminderKey)), "readAt"));
        JsonElement unread = await GetAsync(huda, "/api/v1/notifications/me?unread=true&pageSize=100");
        Assert.DoesNotContain(unread.GetProperty("page").GetProperty("items").EnumerateArray(), n => Text(n, "templateKey") == ReminderKey);

        // It still waits for Reem, who has not decided.
        using HttpClient later = await LaterAsync("reem");
        await AssertWaitingAsync(later, ReminderKey, waiting: 1, handled: 0);
    }

    [Fact]
    public async Task AReviewThatIsRecordedInTheseDays_HandlesIt_AlsoBeforeItIsTold_AndAnEarlierOneOrAnotherEditDoesNot()
    {
        MoveToDate("2030-03-10", 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ActiveInTheYearAsync(w, "2030-08-30");
        await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, "2030-03-10")));
        await RunOnAsync("2030-03-14", 10);
        await AssertToldAsync(waiting: 1, handled: 0);
        using (HttpClient mohamed = await MohamedAsync())
        {
            await ReadAsync(TryPutAsync(mohamed, iep, $"{UrlOfReview(await OnlyIepAsync(mohamed, w.Student))}/my-view", new { text = "تحسّن" }));
            await DrainOutboxAsync();
        }

        await AssertToldAsync(waiting: 1, handled: 0);

        // Whatever day the review names, it is recorded now.
        await RecordAsync("2030-03-12");
        await AssertToldAsync(waiting: 0, handled: 1);

        // At the end of the next term the review comes before the reminder.
        MoveToDate("2030-06-06", 1);
        await RecordAsync("2030-06-05");
        await RunJobAsync(RemindersJob);
        await AssertToldAsync(waiting: 0, handled: 1);

        async Task RecordAsync(string reviewedOn)
        {
            using HttpClient huda = await LaterAsync("huda");
            await ReadAsync(TryPostAsync(huda, iep, "reviews", Review(iep, reviewedOn)));
            await DrainOutboxAsync();
        }
    }

    [Fact]
    public async Task ItIsHandled_OnceTheIepEnded_AndIsNotSentForAStudentWhoLeft()
    {
        MoveToDate("2030-03-14", 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ActiveInTheYearAsync(w, "2030-08-30");
        await WithdrawAsync(w.Ahmed, w.Student);
        await RunJobAsync(RemindersJob);
        await AssertToldAsync(waiting: 0, handled: 0);

        // Back while the term still runs.
        await SendAsync(w.Ahmed, HttpMethod.Put, $"{Students}/{w.Student}/status", new { status = "Active" }, HttpStatusCode.OK);
        await RunJobAsync(RemindersJob);
        await AssertToldAsync(waiting: 1, handled: 0);

        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        await DrainOutboxAsync();
        await AssertToldAsync(waiting: 0, handled: 1);
    }

    [Fact]
    public async Task AMoveOfTheStudent_HandlesItForWhoLosesTheAccess_AndTheNewSupervisorsAreNotRemindedOfTheSameTerm()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();

        // Its second term ends in 60 days.
        using ClassWorld c = await ClassWorldAsync(w);
        await ActivateAsync(w, await DraftAsync(w));
        MoveTo(50, 10);
        await RunJobAsync(RemindersJob);
        using HttpClient huda = await LaterAsync("huda");
        await AssertWaitingAsync(huda, ReminderKey, waiting: 1, handled: 0);

        using HttpClient ahmed = await AhmedAsync();
        await SendAsync(ahmed, HttpMethod.Post, $"{Students}/{w.Student}/transfer",
            new { toBranchId = Jeddah, gradeId = c.School.G1, groupId = c.School.GroupJ }, HttpStatusCode.OK);
        await DrainOutboxAsync();
        await RunJobAsync(RemindersJob);

        await AssertWaitingAsync(huda, ReminderKey, waiting: 0, handled: 1);
        Assert.Empty(await ToldLaterAsync("omar", Jeddah, ReminderKey));
    }

    private async Task<JsonElement> ActiveInTheYearAsync(SectionWorld w, string endDate)
    {
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await SchoolYearAsync(w);
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, endDate));
        await DrainOutboxAsync();
        return iep;
    }

    private static Task SchoolYearAsync(SectionWorld w) =>
        YearAsync(w, "2029-09-01", "2030-06-20", ("T1", "2029-09-01", "2029-12-20"), ("T2", "2030-01-05", "2030-03-28"), ("T3", "2030-04-07", "2030-06-20"));

    private async Task RunOnAsync(string date, int hour)
    {
        MoveToDate(date, hour);
        await RunJobAsync(RemindersJob);
    }

    /// <summary>The same for both Supervisors of the branch.</summary>
    private async Task AssertToldAsync(int waiting, int handled)
    {
        foreach (string name in new[] { "huda", "reem" })
        {
            using HttpClient client = await LaterAsync(name);
            await AssertWaitingAsync(client, ReminderKey, waiting, handled);
        }
    }
}
