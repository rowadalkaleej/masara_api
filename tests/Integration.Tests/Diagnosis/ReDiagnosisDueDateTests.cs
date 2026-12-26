using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 77: when a re-diagnosis is due, and the reminders about an approved diagnosis.</summary>
public sealed class ReDiagnosisDueDateTests(ApiFactory factory) : ReDiagnosisTestBase(factory)
{
    private const string DueKey = "diagnosis.re_diagnosis_due";
    private const string ReviewKey = "diagnosis.review_date_reached";
    private const string InPast = "diagnosis.educational_diagnoses.due_date_in_past";
    private const string StudentLeft = "diagnosis.referrals.student_left";

    [Fact]
    public async Task ASupervisor_SetsChangesAndTakesBackTheDueDate_AndStartingAReDiagnosisClearsIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        await JoinCareTeamAsync(w.World, ApiFactory.Mohamed);
        Assert.True(IsNull(await PageAsync(w.Huda, w.Student), "reDiagnosis"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NoApproved, TrySetDueAsync(w.Huda, w.Student, InDays(30)));
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        AssertNoDate(await ReDiagnosisOfAsync(w.Huda, w.Student), canStart: true);
        Assert.True(IsNull(await ReDiagnosisOfAsync(w.Huda, w.Student), "version"));

        HttpResponseMessage answer = await TrySetDueAsync(w.Huda, w.Student, InDays(30));

        JsonElement set = await ReadAsync(Task.FromResult(answer));
        Assert.Equal($"\"{Version(set)}\"", answer.Headers.ETag!.Tag);
        Assert.Equal((true, InDays(30), await HudaIdAsync()), (Is(set, "canStart"), Text(set, "dueOn"), Id(set.GetProperty("setBy"))));
        AssertNow(set, "setAt");
        Assert.Equal(set.GetRawText(), (await ReDiagnosisOfAsync(w.Layla, w.Student)).GetRawText());

        // Who reads the page sees the date, and starts nothing.
        JsonElement read = await ReDiagnosisOfAsync(w.Mohamed, w.Student);
        Assert.Equal((false, InDays(30)), (Is(read, "canStart"), Text(read, "dueOn")));

        // Today is not in the past. Someone who knows no version, or an older one, loses nothing of what is there.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, InPast, TrySetDueAsync(w.Huda, w.Student, InDays(-1), Version(set)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TrySetDueAsync(w.Layla, w.Student, InDays(5)));
        JsonElement changed = await ReadAsync(TrySetDueAsync(w.Layla, w.Student, InDays(0), Version(set)));
        Assert.Equal(InDays(0), Text(changed, "dueOn"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TrySetDueAsync(w.Huda, w.Student, InDays(5), Version(set)));

        JsonElement takenBack = await ReadAsync(TrySetDueAsync(w.Huda, w.Student, null, Version(changed)));
        AssertNoDate(takenBack, canStart: true);
        JsonElement again = await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(60), Version(takenBack)));

        await StartAgainAsync(w.Huda, w.Student);
        JsonElement cleared = await ReDiagnosisOfAsync(w.Huda, w.Student);
        AssertNoDate(cleared, canStart: false);
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TrySetDueAsync(w.Huda, w.Student, InDays(60), Version(again)));

        JsonElement[] entries = await AuditAsync(w.Ahmed, "ReDiagnosisDueDate", w.Student);
        Assert.Equal([("huda@masara.test", InDays(30)), ("layla@masara.test", InDays(0)), ("huda@masara.test", null), ("huda@masara.test", InDays(60)), ("huda@masara.test", null)],
            entries.OrderBy(e => e.GetProperty("timestamp").GetDateTimeOffset()).Select(e => (Text(e, "userEmail")!, Text(e.GetProperty("newValues"), "DueOn"))));
    }

    [Fact]
    public async Task TwoFirstDueDatesAtOnce_KeepTheFirst()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            """
            insert into diagnosis.re_diagnosis_due_dates ("StudentId", "DueOn", "SetBy", "SetAt")
            values (@student, '2030-01-01', (select "Id" from identity.users limit 1), now())
            """, [("student", w.Student)], () => TrySetDueAsync(w.Huda, w.Student, InDays(5)));

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(late));
        Assert.Equal("2030-01-01", Text(await ReDiagnosisOfAsync(w.Huda, w.Student), "dueOn"));
    }

    [Fact]
    public async Task OnlyASupervisorOfTheStudent_SetsTheDueDate()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        await JoinCareTeamAsync(w.World, ApiFactory.Mohamed);
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);

        foreach (HttpClient reader in new[] { w.Mohamed, manager, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, DiagnosisSupervisorOnly, TrySetDueAsync(reader, w.Student, InDays(30)));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, TrySetDueAsync(w.Omar, w.Student, InDays(30)));
        using HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await TrySetDueAsync(anonymous, w.Student, InDays(30))).StatusCode);
        AssertNoDate(await ReDiagnosisOfAsync(w.Huda, w.Student), canStart: true);
    }

    [Fact]
    public async Task OnTheDueDate_TheSupervisorsOfTheBranchAreRemindedOnce_AndAgainOnAChangedDate_AndNothingStartsByItself()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        JsonElement set = await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(2)));

        // Another student has no due date, and a third one whose date was taken back.
        Guid without = await RegisterAsync(w.Ahmed, Riyadh, "1800000041");
        await ApproveEmptyAsync(w, await StartAsync(w.Huda, without), w.World.Catalog.Developmental);
        Guid takenBack = await RegisterAsync(w.Ahmed, Riyadh, "1800000042");
        await ApproveEmptyAsync(w, await StartAsync(w.Huda, takenBack), w.World.Catalog.Developmental);
        await ReadAsync(TrySetDueAsync(w.Huda, takenBack, null, Version(await ReadAsync(TrySetDueAsync(w.Huda, takenBack, InDays(2))))));
        await DrainOutboxAsync();
        Factory.Console.Clear();

        // 23:00 of the day before in Riyadh.
        MoveTo(1, 23);
        await RunDueAsync();
        Assert.Empty(await ToldLaterAsync("huda", Riyadh, DueKey));

        // 01:00 of the day itself, when it is still the day before in UTC.
        MoveTo(1, 1);
        await RunDueAsync();
        await RunDueAsync();
        foreach (string name in new[] { "huda", "reem" })
        {
            JsonElement reminder = Assert.Single(await ToldLaterAsync(name, Riyadh, DueKey));
            Assert.Equal($"/diagnosis/students/{w.Student}", Text(reminder, "link"));
            Assert.Contains("سالم", Text(reminder, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain("Developmental", reminder.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Empty(await ToldLaterAsync("omar", Jeddah, DueKey));
        Assert.Empty(await ToldLaterAsync("layla", null, DueKey));

        // The reminder changes nothing that someone may be editing.
        using (HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh))
        {
            await ReadAsync(TrySetDueAsync(huda, w.Student, InDays(3), Version(set)));
        }

        MoveTo(2, 12);
        await RunDueAsync();
        Assert.Single(await ToldLaterAsync("huda", Riyadh, DueKey));
        MoveTo(1, 12);
        await RunDueAsync();
        Assert.Equal(2, (await ToldLaterAsync("huda", Riyadh, DueKey)).Length);

        // Years later nobody was told of the others, and the platform started nothing.
        MoveTo(800, 12);
        await RunDueAsync();
        Assert.Equal(2, (await ToldLaterAsync("huda", Riyadh, DueKey)).Length);
        Assert.Equal(3, await Factory.ScalarAsync<long>("select count(*) from diagnosis.educational_diagnoses"));
        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains("[notifications:console]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheReviewDate_OfADiagnosisWithALaterApprovedOne_RemindsNobody()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental, "UnderObservation", InDays(2));
        JsonElement started = await StartAgainAsync(w.Huda, w.Student);
        await ReadAsync(TrySignAsync(w.Huda, Id(Assert.Single(SectionsOf(started)))));
        await ReadAsync(TryApproveAsync(w.Huda, Id(started), Approval(w.World.Catalog.Developmental, [], "UnderObservation", reviewDate: InDays(5))));

        // One that is only started holds it back, until it is cancelled.
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000043");
        Guid observed = await StartAsync(w.Huda, other);
        await ApproveEmptyAsync(w, observed, w.World.Catalog.Developmental, "UnderObservation", InDays(2));
        Guid open = Id(await StartAgainAsync(w.Huda, other));

        MoveTo(3, 12);
        await RunJobAsync("diagnosis.review-reminders");
        Assert.Empty(await ToldLaterAsync("huda", Riyadh, ReviewKey));
        using (HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh))
        {
            await ReadAsync(TryCancelAsync(huda, open));
        }

        await RunJobAsync("diagnosis.review-reminders");
        Assert.Equal([$"/diagnosis/educational-diagnoses/{observed}"], (await ToldLaterAsync("huda", Riyadh, ReviewKey)).Select(n => Text(n, "link")));

        MoveTo(3, 12);
        await RunJobAsync("diagnosis.review-reminders");
        Assert.Equal(new[] { observed, Id(started) }.Select(d => $"/diagnosis/educational-diagnoses/{d}").Order(StringComparer.Ordinal),
            (await ToldLaterAsync("huda", Riyadh, ReviewKey)).Select(n => Text(n, "link")!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ForAStudentWhoLeft_NoReDiagnosisStarts_NoDateIsSet_AndNobodyIsReminded()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        Guid stays = await RegisterAsync(w.Ahmed, Riyadh, "1800000044");
        Guid observed = await StartAsync(w.Huda, stays);
        foreach ((Guid student, Guid diagnosis) in new[] { (w.Student, w.Diagnosis), (stays, observed) })
        {
            await ApproveEmptyAsync(w, diagnosis, w.World.Catalog.Developmental, "UnderObservation", InDays(2));
            await ReadAsync(TrySetDueAsync(w.Huda, student, InDays(2)));
        }

        await WithdrawAsync(w.Ahmed, w.Student);

        JsonElement left = await ReDiagnosisOfAsync(w.Huda, w.Student);
        Assert.Equal((false, InDays(2)), (Is(left, "canStart"), Text(left, "dueOn")));
        Assert.True(Is(await ReDiagnosisOfAsync(w.Huda, stays), "canStart"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, StudentLeft, TryStartAgainAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Conflict, StudentLeft, TrySetDueAsync(w.Huda, w.Student, InDays(5), Version(left)));

        // Who has no access is not told that the student left.
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, TryStartAgainAsync(w.Omar, w.Student));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, TrySetDueAsync(w.Omar, w.Student, InDays(5), Version(left)));

        MoveTo(3, 12);
        await RunJobAsync("diagnosis.review-reminders");
        await RunDueAsync();
        Assert.Equal([$"/diagnosis/educational-diagnoses/{observed}"], (await ToldLaterAsync("huda", Riyadh, ReviewKey)).Select(n => Text(n, "link")));
        Assert.Equal([$"/diagnosis/students/{stays}"], (await ToldLaterAsync("huda", Riyadh, DueKey)).Select(n => Text(n, "link")));

        // The date can still be taken back.
        using HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        JsonElement cleared = await ReadAsync(TrySetDueAsync(huda, w.Student, null, Version(await ReDiagnosisOfAsync(huda, w.Student))));
        Assert.True(IsNull(cleared, "dueOn"));
    }

    [Fact]
    public async Task AfterTheStudentMoved_TheSupervisorsOfTheNewBranchReviewApproveStartAndAreReminded_AndThoseOfTheOldOneNoLonger()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        object approval = Approval(w.World.Catalog.Developmental, s.Decisions, "UnderObservation", reviewDate: InDays(2));

        await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, TryReviewAsync(w.Huda, w.Diagnosis));
        await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, TryApproveAsync(w.Huda, w.Diagnosis, approval));
        await ReviewAsync(w.Omar, w.Diagnosis);
        Assert.Equal("Approved", Text(await ReadAsync(TryApproveAsync(w.Omar, w.Diagnosis, approval)), "state"));

        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, TrySetDueAsync(w.Huda, w.Student, InDays(2)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, TryStartAgainAsync(w.Huda, w.Student));
        await ReadAsync(TrySetDueAsync(w.Omar, w.Student, InDays(2)));

        MoveTo(3, 12);
        await RunJobAsync("diagnosis.review-reminders");
        await RunDueAsync();
        foreach (string key in new[] { ReviewKey, DueKey })
        {
            Assert.Single(await ToldLaterAsync("omar", Jeddah, key));
            Assert.Empty(await ToldLaterAsync("huda", Riyadh, key));
        }

        // Mohamed had the section and is left behind in Riyadh, where he still is on the care team by name.
        using HttpClient omar = await Factory.SignInAsync("omar@masara.test", NewPassword, Jeddah);
        JsonElement speech = await SectionOfAsync(omar, await StartAgainAsync(omar, w.Student), w.Entries.Speech);
        Assert.True(IsNull(speech, "assignee"));
        Assert.True(Is(speech, "canFill"));
    }

    [Fact]
    public async Task CancellingAReDiagnosis_BringsBackTheDueDateItsStartCleared_EachTime()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(30)));

        foreach (HttpClient supervisor in new[] { w.Layla, w.Huda })
        {
            Guid started = Id(await StartAgainAsync(w.Huda, w.Student));
            AssertNoDate(await ReDiagnosisOfAsync(w.Huda, w.Student), canStart: false);

            await ReadAsync(TryCancelAsync(supervisor, started));

            // Who changed it last is the one who cancelled.
            JsonElement back = await ReDiagnosisOfAsync(w.Huda, w.Student);
            Guid by = supervisor == w.Huda ? await HudaIdAsync() : await Factory.UserIdAsync("layla@masara.test");
            Assert.Equal((true, InDays(30), by), (Is(back, "canStart"), Text(back, "dueOn"), Id(back.GetProperty("setBy"))));
            AssertNow(back, "setAt");
        }
    }

    [Theory]
    [InlineData(5, false, 5)]
    [InlineData(5, true, null)]
    [InlineData(null, true, null)]
    public async Task ADueDateSetOrTakenBackDuringTheReDiagnosis_Stays_WhenItIsCancelled(int? setTo, bool takenBack, int? left)
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(30)));
        Guid started = Id(await StartAgainAsync(w.Huda, w.Student));
        if (setTo is { } days)
        {
            await SetAsync(InDays(days));
        }

        if (takenBack)
        {
            await SetAsync(null);
        }

        await ReadAsync(TryCancelAsync(w.Huda, started));

        Assert.Equal(left is { } on ? InDays(on) : null, Text(await ReDiagnosisOfAsync(w.Huda, w.Student), "dueOn"));

        async Task SetAsync(string? dueOn) =>
            await ReadAsync(TrySetDueAsync(w.Huda, w.Student, dueOn, Version(await ReDiagnosisOfAsync(w.Huda, w.Student))));
    }

    [Fact]
    public async Task AfterTheApprovalOfAReDiagnosis_TheDueDateItsStartClearedStaysGone_AlsoWhenTheNextOneIsCancelled()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(30)));

        await ApproveAgainAsync(w.Huda, Id(await StartAgainAsync(w.Huda, w.Student)), w.World.Catalog.Developmental);

        AssertNoDate(await ReDiagnosisOfAsync(w.Huda, w.Student), canStart: true);
        await ReadAsync(TryCancelAsync(w.Huda, Id(await StartAgainAsync(w.Huda, w.Student))));
        AssertNoDate(await ReDiagnosisOfAsync(w.Huda, w.Student), canStart: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADueDateThatComesBackInThePast_IsToldByTheNextRun_UnlessItWasToldBefore(bool toldBefore)
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        string due = InDays(1);
        await ReadAsync(TrySetDueAsync(w.Huda, w.Student, due));
        if (toldBefore)
        {
            MoveTo(1, 10);
            await RunDueAsync();
        }

        using HttpClient starts = await HudaAgainAsync();
        Guid started = Id(await StartAgainAsync(starts, w.Student));
        MoveTo(3, 10);
        await RunDueAsync();
        Assert.Equal(toldBefore ? 1 : 0, (await ToldLaterAsync("huda", Riyadh, DueKey)).Length);

        using HttpClient cancels = await HudaAgainAsync();
        await ReadAsync(TryCancelAsync(cancels, started));
        Assert.Equal(due, Text(await ReDiagnosisOfAsync(cancels, w.Student), "dueOn"));
        await RunDueAsync();
        await RunDueAsync();
        Assert.Single(await ToldLaterAsync("huda", Riyadh, DueKey));
    }

    [Fact]
    public async Task ADueDateChangedAtTheMomentAReDiagnosisStarts_IsNotLost()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(30)));

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            """
            update diagnosis.re_diagnosis_due_dates set "DueOn" = '2030-01-01' where "StudentId" = @student
            """, [("student", w.Student)], () => TryStartAgainAsync(w.Huda, w.Student));

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(late));
        JsonElement kept = await ReDiagnosisOfAsync(w.Huda, w.Student);
        Assert.Equal((true, "2030-01-01"), (Is(kept, "canStart"), Text(kept, "dueOn")));

        // It is the changed date that the next start clears and its cancelling brings back.
        Guid started = Id(await StartAgainAsync(w.Huda, w.Student));
        AssertNoDate(await ReDiagnosisOfAsync(w.Huda, w.Student), canStart: false);
        await ReadAsync(TryCancelAsync(w.Huda, started));
        Assert.Equal("2030-01-01", Text(await ReDiagnosisOfAsync(w.Huda, w.Student), "dueOn"));
    }

    [Fact]
    public async Task ADueDateSetAtTheMomentOfTheCancelling_IsNotLost()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(30)));
        Guid started = Id(await StartAgainAsync(w.Huda, w.Student));

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            """
            update diagnosis.re_diagnosis_due_dates set "DueOn" = '2030-01-01' where "StudentId" = @student
            """, [("student", w.Student)], () => TryCancelAsync(w.Huda, started));

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(late));
        Assert.Equal("InProgress", Text(await GetAsync(w.Huda, DiagnosisUrl(started)), "state"));
        Assert.Equal("2030-01-01", Text(await ReDiagnosisOfAsync(w.Huda, w.Student), "dueOn"));
    }

    [Fact]
    public async Task WhileADiagnosisIsInProgressOrSubmitted_NobodyIsReminded_AndOnceItIsCancelledTheNextRunReminds()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        JsonElement started = await StartAgainAsync(w.Huda, w.Student);
        await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(1)));

        MoveTo(1, 12);
        using HttpClient huda = await HudaAgainAsync();
        await RunDueAsync();
        Assert.Empty(await ToldAsync(huda, DueKey));
        await ReadAsync(TrySignAsync(huda, Id(Assert.Single(SectionsOf(started)))));
        Assert.Equal("Submitted", Text(await GetAsync(huda, DiagnosisUrl(Id(started))), "state"));
        await RunDueAsync();
        Assert.Empty(await ToldAsync(huda, DueKey));

        await ReadAsync(TryCancelAsync(huda, Id(started)));
        await RunDueAsync();
        await RunDueAsync();
        Assert.Single(await ToldAsync(huda, DueKey));
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(1, 3, false)]
    [InlineData(2, 1, true)]
    public async Task AnApproval_ClearsADueDateThatHasComeByThen_SoThatNobodyIsRemindedOfIt_AndLeavesALaterOne(int dueIn, int approvedIn, bool stays)
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        JsonElement started = await StartAgainAsync(w.Huda, w.Student);
        string due = InDays(dueIn);
        await ReadAsync(TrySetDueAsync(w.Huda, w.Student, due));

        // 01:00 in Riyadh, when it is still the day before in UTC.
        MoveTo(approvedIn, 1);
        using HttpClient huda = await HudaAgainAsync();
        await ApproveAgainAsync(huda, Id(started), w.World.Catalog.Developmental);

        Assert.Equal(stays ? due : null, Text(await ReDiagnosisOfAsync(huda, w.Student), "dueOn"));
        MoveTo(1, 12);
        await RunDueAsync();
        Assert.Equal(stays ? 1 : 0, (await ToldLaterAsync("huda", Riyadh, DueKey)).Length);
    }

    [Fact]
    public async Task ADueDateSetAtTheMomentOfTheApproval_IsNotLost_AndOneSetFromAnOlderPageIsRefused()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        JsonElement started = await StartAgainAsync(w.Huda, w.Student);
        JsonElement set = await ReadAsync(TrySetDueAsync(w.Huda, w.Student, InDays(0)));
        await ReadAsync(TrySignAsync(w.Huda, Id(Assert.Single(SectionsOf(started)))));
        object approval = Approval(w.World.Catalog.Developmental, []);

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            """
            update diagnosis.re_diagnosis_due_dates set "DueOn" = '2030-01-01' where "StudentId" = @student
            """, [("student", w.Student)], () => TryApproveAsync(w.Huda, Id(started), approval));

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(late));
        Assert.Equal("Submitted", Text(await GetAsync(w.Huda, DiagnosisUrl(Id(started))), "state"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TrySetDueAsync(w.Huda, w.Student, InDays(9), Version(set)));
        await ReadAsync(TryApproveAsync(w.Huda, Id(started), approval));
        Assert.Equal("2030-01-01", Text(await ReDiagnosisOfAsync(w.Huda, w.Student), "dueOn"));
    }

    private Task<HttpClient> HudaAgainAsync() => Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);

    private static Task<HttpResponseMessage> TrySetDueAsync(HttpClient client, Guid student, string? dueOn, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{Diagnosis}/students/{student}/re-diagnosis-due-date", new { dueOn }, version);

    private static async Task<JsonElement> ReDiagnosisOfAsync(HttpClient client, Guid student) =>
        (await PageAsync(client, student)).GetProperty("reDiagnosis");

    private static void AssertNoDate(JsonElement reDiagnosis, bool canStart)
    {
        Assert.Equal(canStart, Is(reDiagnosis, "canStart"));
        Assert.All(["dueOn", "setBy", "setAt"], p => Assert.True(IsNull(reDiagnosis, p), p));
    }

    private Task RunDueAsync() => RunJobAsync("diagnosis.re-diagnosis-reminders");
}
