using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 83: moving the end date of an Active IEP, where the IEP stands around it, and who is told. On the standard
/// template the notice period is 14 days and the grace period 7. The tests run on a clock that they move.</summary>
public sealed class IepEndDateTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string TooEarly = "iep.end_date.too_early";
    private const string MovesEarlier = "iep.end_date.moves_earlier";
    private const string NoticeKey = "iep.notice_started";
    private const string NoticesJob = "iep.end-notices";

    [Fact]
    public async Task ALaterEndDate_TakesTheServicesWithoutADateAlong_AndLeavesWhatSomebodySet()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);

        // Two sessions a week each: without dates, to a day within the IEP, wholly after it, and with a total by hand.
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: "2030-01-01", endDate: "2030-01-21"));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: "2030-02-10", endDate: "2030-03-10"));
        JsonElement read = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(SessionServices(read)[3], "/total"), new { totalSessions = 5 }));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.end_date.active_only", TryMoveEndAsync(w.Huda, iep, "2030-02-28"));
        await ReadyAsync(w, iep);
        read = await ReadAsync(TryActivateAsync(w.Huda, iep, "2030-01-28"));
        Assert.Equal([4, 2, 0, 5], SessionServices(read).Select(s => Number(s, "totalSessions")));

        read = await ReadAsync(TryMoveEndAsync(w.Huda, iep, "2030-02-28", Version(read)));

        // 45 days are 7 weeks. The third one runs for 19 days of the IEP now, which are 3 weeks.
        Assert.Equal(("Active", "2030-01-15", "2030-02-28"), (Text(read, "status"), Text(read, "startDate"), Text(read, "endDate")));
        Assert.Equal([14, 2, 6, 5], SessionServices(read).Select(s => Number(s, "totalSessions")));
        Assert.Equal([(null, null), ("2030-01-01", "2030-01-21"), ("2030-02-10", "2030-03-10"), (null, null)],
            SessionServices(read).Select(s => (Text(s, "startDate"), Text(s, "endDate"))));

        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal(("EndDateChanged", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("endDate", "2030-01-28", "2030-02-28"), ("sessions", "4", "14"), ("sessions", "0", "6")], ChangesOf(line));
        Assert.Equal(1, await RaisedAsync("IepEndDateChanged"));
        string raised = await Factory.ScalarAsync<string>("select content::text from shared.outbox_messages where type like 'Iep.Contracts.Ieps.IepEndDateChanged,%'");
        Assert.All(["2030-01-28", "2030-02-28"], d => Assert.Contains(d, raised, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnEarlierEndDate_IsConfirmed_AndIsLoggedAndRaisedLikeALaterOne()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(await ServiceAsync(w, "SPEECH"), w.MohamedId));
        await ReadyAsync(w, iep);
        await ReadAsync(TryActivateAsync(w.Huda, iep, "2030-02-28"));

        // Nothing has a day, so none loses it. It is asked all the same.
        JsonElement asked = await ReadAsync(TryMoveEndAsync(w.Huda, iep, "2030-01-28"), HttpStatusCode.Conflict);
        Assert.Equal((MovesEarlier, 0), (Text(asked, "code"), Number(asked, "count")));
        Assert.Equal("2030-02-28", Text(await OnlyIepAsync(w.Huda, w.Student), "endDate"));

        JsonElement read = await ReadAsync(TryMoveEndAsync(w.Huda, iep, "2030-01-28", confirmed: 0));

        Assert.Equal(("Active", "2030-01-28", 4), (Text(read, "status"), Text(read, "endDate"), Number(SessionServices(read)[0], "totalSessions")));
        Assert.Equal(("Notice", 13), (Text(read.GetProperty("ending"), "period"), Number(read.GetProperty("ending"), "endsInDays")));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal("EndDateChanged", Text(line, "kind"));
        Assert.Equal([("endDate", "2030-02-28", "2030-01-28"), ("sessions", "14", "4")], ChangesOf(line));
        Assert.Equal(1, await RaisedAsync("IepEndDateChanged"));
    }

    [Fact]
    public async Task AnEarlierEndDate_HasANoticeOfItsOwn_AndADateThatComesBackIsToldAgain()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        (string near, string far) = (InDays(10), InDays(60));
        await ReadAsync(TryActivateAsync(w.Huda, iep, far));
        await RunJobAsync(NoticesJob);
        await AssertWaitingAsync(w.Huda, NoticeKey, waiting: 0, handled: 0);

        await ReadAsync(TryMoveEndAsync(w.Huda, iep, near, confirmed: 0));
        await RunJobAsync(NoticesJob);
        await AssertWaitingAsync(w.Huda, NoticeKey, waiting: 1, handled: 0);
        await ReadAsync(TryMoveEndAsync(w.Huda, iep, far));
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, NoticeKey, waiting: 0, handled: 1);

        await ReadAsync(TryMoveEndAsync(w.Huda, iep, near, confirmed: 0));
        await DrainOutboxAsync();
        await RunJobAsync(NoticesJob);
        await AssertWaitingAsync(w.Huda, NoticeKey, waiting: 1, handled: 1);
    }

    [Fact]
    public async Task TheEndDate_DoesNotMoveToADayThatIsPast()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await ReadAsync(TryActivateAsync(w.Huda, iep, "2030-01-28"));
        int lines = (await HistoryAsync(w.Huda, iep)).Length;

        await AssertInvalidAsync(TryMoveEndAsync(w.Huda, iep, null), "endDate");
        JsonElement refused = await ReadAsync(TryMoveEndAsync(w.Huda, iep, "2030-01-14", confirmed: 0), HttpStatusCode.BadRequest);
        Assert.Equal((TooEarly, "2030-01-15"), (Text(refused, "code"), Text(refused, "earliest")));

        // The day it has changes nothing.
        await ReadAsync(TryMoveEndAsync(w.Huda, iep, "2030-01-28"));
        Assert.Equal((lines, 0), ((await HistoryAsync(w.Huda, iep)).Length, await RaisedAsync("IepEndDateChanged")));

        // In the grace period it moves to today at the earliest.
        MoveToDate("2030-02-02", 10);
        using HttpClient huda = await LaterAsync("huda");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, TooEarly, TryMoveEndAsync(huda, iep, "2030-02-01"));
        JsonElement ending = (await ReadAsync(TryMoveEndAsync(huda, iep, "2030-02-02"))).GetProperty("ending");
        Assert.Equal(("Notice", 0), (Text(ending, "period"), Number(ending, "endsInDays")));
    }

    [Fact]
    public async Task OnlyASupervisor_MovesTheEndDate_OrSetsTheNoticeAndGracePeriod()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));

        await AssertOnlySupervisorsAsync(w, iep,
            (HttpMethod.Put, "end-date", new { endDate = InDays(300) }), (HttpMethod.Put, "settings", SettingsWith(iep, s => (s["noticeDays"], s["graceDays"]) = (30, 10))));
        Assert.False(Is(await OnlyIepAsync(w.Mohamed, w.Student), "canChangeEndDate"));
        Assert.True(Is(await OnlyIepAsync(w.Huda, w.Student), "canChangeEndDate"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryMoveEndAsync(w.Layla, iep, InDays(300), Version(iep) + 1));

        await ReadAsync(TryMoveEndAsync(w.Layla, iep, InDays(300), Version(iep)));
        JsonElement read = await ReadAsync(TryPutAsync(w.Layla, iep, "settings", SettingsWith(iep, s => (s["noticeDays"], s["graceDays"]) = (30, 10))));
        Assert.Equal((30, 10), (Number(read.GetProperty("settings"), "noticeDays"), Number(read.GetProperty("settings"), "graceDays")));
    }

    [Fact]
    public async Task WhereItStands_GoesByTheDayInTheBranch()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(20)));

        // 15 days before the end, at 23:00 in Riyadh, and two hours later, when it is still the same day in UTC.
        MoveTo(5, 23);
        Assert.True(IsNull(await ReadLaterAsync(), "ending"));
        MoveTo(1, 1);
        await AssertStandsAsync("Notice", endsInDays: 14, completesInDays: 22);

        // The last day still belongs to it, and the grace period starts after it.
        MoveTo(14, 23);
        await AssertStandsAsync("Notice", endsInDays: 0, completesInDays: 8);
        MoveTo(1, 1);
        await AssertStandsAsync("Grace", endsInDays: null, completesInDays: 7);

        // It is Active until then, and late work can still be entered.
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryPostAsync(huda, iep, "consultations", new { heldOn = InDays(-1), participants = "محمد", topic = "النطق" }));

        async Task<JsonElement> ReadLaterAsync()
        {
            using HttpClient mohamed = await MohamedAsync();
            return await GetAsync(mohamed, IepUrl(Id(iep)));
        }

        async Task AssertStandsAsync(string period, int? endsInDays, int completesInDays)
        {
            JsonElement read = await ReadLaterAsync();
            JsonElement ending = read.GetProperty("ending");
            Assert.Equal(("Active", period, endsInDays, InDays(completesInDays)),
                (Text(read, "status"), Text(ending, "period"), Number(ending, "endsInDays"), Text(ending, "completesOn")));
        }
    }

    [Fact]
    public async Task WhatIsUnfinished_IsNamed()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid time, Guid social) = (await AccommodationAsync(w, "TIME"), await ServiceAsync(w, "SOCIAL"));
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(10)));
        Assert.Empty(Unfinished(iep));

        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"], Words(new { en = "Says a name" })));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", new { accommodationId = time, forAllSubjects = true }));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => (s["behaviourPlan"], s["consultation"]) = ("Required", "Required"))));

        // A rejected one waits for its author, and not for a Supervisor.
        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep, "Says a name")));
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);

        Assert.Equal(
            [
                ("PendingObjective", "Tells a story"), ("AccommodationSuggestion", "Entry TIME"), ("SupportServiceSuggestion", "Entry SOCIAL"),
                ("ObjectiveWithoutResponsible", "Counts to ten"), ("EmptySection", "BehaviourPlan"), ("EmptySection", "Consultation"),
            ],
            Unfinished(await OnlyIepAsync(w.Huda, w.Student)));
    }

    [Fact]
    public async Task WhenTheNoticePeriodStarts_TheSupervisorsAndTheCareTeamAreToldOnce_AndAgainForAnotherEndDate()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        string endDate = InDays(20);
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, endDate));

        MoveTo(5, 23);
        await RunJobAsync(NoticesJob);
        await AssertToldAsync(waiting: 0, handled: 0);
        MoveTo(1, 1);
        await RunJobAsync(NoticesJob);
        await RunJobAsync(NoticesJob);
        await AssertToldAsync(waiting: 1, handled: 0);
        JsonElement told = Assert.Single(await ToldLaterAsync("reem", Riyadh, NoticeKey));
        Assert.Equal(IepLink(iep), Text(told, "link"));
        Assert.All(["bodyAr", "bodyEn"], b => Assert.Contains(endDate, Text(told, b), StringComparison.Ordinal));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        Assert.Empty(await ToldLaterAsync("omar", Jeddah, NoticeKey));
        Assert.Empty(await ToldLaterAsync("layla", null, NoticeKey));

        // A longer notice period is for the same end date, and telling changed nothing on the IEP.
        using (HttpClient huda = await LaterAsync("huda"))
        {
            await ReadAsync(TryPutAsync(huda, iep, "settings", SettingsWith(iep, s => s["noticeDays"] = 20), Version(iep)));
            await RunJobAsync(NoticesJob);
            await AssertToldAsync(waiting: 1, handled: 0);

            // 34 days from now. With 20 days of notice, the new notice period starts in 14.
            await ReadAsync(TryMoveEndAsync(huda, iep, InDays(34)));
        }

        await DrainOutboxAsync();
        await AssertToldAsync(waiting: 0, handled: 1);
        MoveTo(13, 12);
        await RunJobAsync(NoticesJob);
        await AssertToldAsync(waiting: 0, handled: 1);
        MoveTo(1, 12);
        await RunJobAsync(NoticesJob);
        await AssertToldAsync(waiting: 1, handled: 1);

        // Moved within the notice period: the message with the old date is handled, and the new date is told.
        MoveTo(10, 12);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            await ReadAsync(TryMoveEndAsync(huda, iep, InDays(15)));
        }

        await RunJobAsync(NoticesJob);
        await AssertToldAsync(waiting: 1, handled: 2);

        async Task AssertToldAsync(int waiting, int handled)
        {
            using HttpClient huda = await LaterAsync("huda");
            using HttpClient second = await LaterAsync("reem");
            using HttpClient mohamed = await MohamedAsync();
            foreach (HttpClient client in new[] { huda, second, mohamed })
            {
                await AssertWaitingAsync(client, NoticeKey, waiting, handled);
            }
        }
    }

    [Theory]
    [InlineData(23, 1)] // the job missed the whole notice period, and the grace period runs
    [InlineData(28, 0)] // both are over: the IEP is completed in the same round
    public async Task AJobThatMissedDays_TellsOnItsNextRun_WhileTheIepIsNotOver(int days, int told)
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(20)));

        MoveTo(days, 10);
        await RunJobAsync(NoticesJob);

        Assert.Equal(told, (await ToldLaterAsync("huda", Riyadh, NoticeKey)).Length);
    }

    private static (string? Kind, string? Name)[] Unfinished(JsonElement iep) =>
    [
        .. iep.GetProperty("ending").GetProperty("unfinished").EnumerateArray()
            .Select(u => (Text(u, "kind"), IsNull(u, "name") ? Text(u, "section") : Text(u.GetProperty("name"), "en"))),
    ];
}
