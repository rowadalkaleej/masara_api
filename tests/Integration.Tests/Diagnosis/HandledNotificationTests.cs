using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 213: when one Supervisor deals with something, the others are no longer waited for. Huda and Reem
/// are Supervisors in Riyadh.</summary>
public sealed class HandledNotificationTests(ApiFactory factory) : ReDiagnosisTestBase(factory)
{
    private const string ReferralKey = "diagnosis.referral_submitted";
    private const string UploadedKey = "diagnosis.report_uploaded";
    private const string SubmittedKey = "diagnosis.educational_diagnosis_submitted";
    private const string ReportKey = "diagnosis.report_expected";
    private const string ReviewKey = "diagnosis.review_date_reached";
    private const string DueKey = "diagnosis.re_diagnosis_due";
    private const string AddedKey = "diagnosis.medical_diagnosis_added";
    private const string ReassignKey = "diagnosis.sections_to_reassign";

    [Fact]
    public async Task ADecidedReferral_IsHandledForTheOtherSupervisors_AndAnotherOneStillWaits()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid[] referrals = [await ReferAsync(w, w.Student), await ReferAsync(w, w.Student), await ReferAsync(w, w.Student)];
        await DrainOutboxAsync();

        // Opening it is not dealing with it.
        await GetAsync(w.Huda, ReferralUrl(referrals[0]));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReferralKey, waiting: 3, handled: 0);

        await DeclineAsync(w.Huda, referrals[0]);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReferralKey, waiting: 2, handled: 1);

        await SendAsync(w.Huda, HttpMethod.Post, $"{ReferralUrl(referrals[1])}/accept", null, HttpStatusCode.OK);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReferralKey, waiting: 1, handled: 2);
        JsonElement left = Assert.Single(await ToldAsync(reem, ReferralKey), n => IsNull(n, "handledAt"));
        Assert.Equal($"/diagnosis/referrals/{referrals[2]}", Text(left, "link"));
    }

    [Fact]
    public async Task WhatWasDealtWithBeforeAnyoneWasTold_IsNotTold_AndWhatIsHandledStaysAsItWas()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await DeclineAsync(w.Huda, await ReferAsync(w, w.Student));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(reem, ReferralKey));

        Guid referral = await ReferAsync(w, w.Student);
        Guid other = await ReferAsync(w, w.Student);
        await DrainOutboxAsync();
        await DeclineAsync(w.Huda, referral);
        await DrainOutboxAsync();
        string? handled = Text(Assert.Single(await ToldAsync(reem, ReferralKey), n => !IsNull(n, "handledAt")), "handledAt");

        await DeclineAsync(w.Huda, other);
        await DrainOutboxAsync();
        Assert.Contains(await ToldAsync(reem, ReferralKey), n => Text(n, "handledAt") == handled);
        await AssertWaitingAsync(reem, ReferralKey, waiting: 0, handled: 2);
    }

    [Fact]
    public async Task AfterTheStudentMoved_ItIsHandledForTheSupervisorsOfTheOldBranchToo()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid referral = await ReferAsync(w, w.Student);
        await DrainOutboxAsync();
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, ReferralKey, waiting: 1, handled: 0);

        await DeclineAsync(w.Omar, referral);
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, ReferralKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task ASubmittedDiagnosis_IsHandledWhenASectionIsReturned_AndToldAgain_AndHandledWhenItIsApproved()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Submitted s = await SubmitAsync(w);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, SubmittedKey, waiting: 1, handled: 0);

        await ReadAsync(TryReturnAsync(w.Huda, s.Section));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, SubmittedKey, waiting: 0, handled: 1);

        await ReadAsync(TrySignWithAsync(w.Mohamed, s.Section, [Propose(s.Eye, "Monitor", 2), Propose(s.Words, "NoAction", 3), Propose(s.Name, "AddToIep", 1)]));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, SubmittedKey, waiting: 1, handled: 1);

        await ApproveAsync(s);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, SubmittedKey, waiting: 0, handled: 2);
    }

    [Fact]
    public async Task ASubmittedDiagnosis_IsHandledWhenItIsCancelled_OrGetsAnotherSection()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await SubmitAsync(w);
        await DrainOutboxAsync();

        Guid psychology = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, w.MohamedId));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, SubmittedKey, waiting: 0, handled: 1);

        await ReadAsync(TrySignAsync(w.Mohamed, psychology));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, SubmittedKey, waiting: 1, handled: 1);

        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, SubmittedKey, waiting: 0, handled: 2);
    }

    [Fact]
    public async Task AnAcceptedReportOfAGuardian_IsHandled_AndAnotherOneStillWaits()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid record = Id(await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism }));
        JsonElement upload = await UploadAsync(guardian, w.Student);
        await UploadAsync(guardian, w.Student);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, UploadedKey, waiting: 2, handled: 0);

        await AcceptAsync(w.Huda, upload, record);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, UploadedKey, waiting: 1, handled: 1);
    }

    [Fact]
    public async Task AnExpectedReport_IsHandledWhenItComes_IsExpectedLater_OrIsNotOwedAnyMore()
    {
        MoveTo(1, 10);
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        var records = new JsonElement[6];
        for (int i = 0; i < records.Length; i++)
        {
            records[i] = await ExpectAsync(w.Huda, await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism }), InDays(0));
        }

        await RunJobAsync("diagnosis.report-reminders");
        await AssertWaitingAsync(reem, ReportKey, waiting: 6, handled: 0);

        // Another kind of file is not the report.
        await AttachAsync(w.Huda, records[0], "AssessmentReport");
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReportKey, waiting: 6, handled: 0);

        await AttachAsync(w.Huda, records[1], "Report");
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReportKey, waiting: 5, handled: 1);

        await ExpectAsync(w.Huda, records[2], InDays(1));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReportKey, waiting: 4, handled: 2);

        await ExpectAsync(w.Huda, records[3], null, notRequired: true);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReportKey, waiting: 3, handled: 3);

        await ReadAsync(MarkAsync(w.Huda, records[4]));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReportKey, waiting: 2, handled: 4);

        await AcceptAsync(w.Huda, await UploadAsync(guardian, w.Student), Id(records[5]));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReportKey, waiting: 1, handled: 5);
    }

    [Fact]
    public async Task AReviewDateThatCame_IsHandledWhenAReDiagnosisStarts()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental, "UnderObservation", InDays(0));
        await RunJobAsync("diagnosis.review-reminders");
        await AssertWaitingAsync(reem, ReviewKey, waiting: 1, handled: 0);

        await StartAgainAsync(w.Huda, w.Student);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReviewKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task AReDiagnosisThatIsDue_IsHandledWhenItStarts_OrWhenItsDateChanges()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid[] students = [w.Student, await RegisterAsync(w.Ahmed, Riyadh, "1800000043"), await RegisterAsync(w.Ahmed, Riyadh, "1800000044")];
        List<uint> versions = [];
        foreach (Guid student in students)
        {
            await ApproveEmptyAsync(w, student == w.Student ? w.Diagnosis : await StartAsync(w.Huda, student), w.World.Catalog.Developmental);
            versions.Add(Version(await SetDueAsync(w.Huda, student, InDays(0), null)));
        }

        await RunJobAsync("diagnosis.re-diagnosis-reminders");
        await AssertWaitingAsync(reem, DueKey, waiting: 3, handled: 0);

        await StartAgainAsync(w.Huda, students[0]);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, DueKey, waiting: 2, handled: 1);

        uint changed = Version(await SetDueAsync(w.Huda, students[1], InDays(1), versions[1]));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, DueKey, waiting: 1, handled: 2);
        Assert.Equal(students[2], Assert.Single(await ToldAsync(reem, DueKey), n => IsNull(n, "handledAt")).GetProperty("studentId").GetGuid());

        // The new date is told of on its own.
        MoveTo(1, 10);
        await RunJobAsync("diagnosis.re-diagnosis-reminders");
        using HttpClient later = await Factory.SignInAsync("reem@masara.test", NewPassword, Riyadh);
        await AssertWaitingAsync(later, DueKey, waiting: 2, handled: 2);

        using HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        await SetDueAsync(huda, students[1], null, changed);
        await DrainOutboxAsync();
        await AssertWaitingAsync(later, DueKey, waiting: 1, handled: 3);
    }

    [Fact]
    public async Task AMedicalDiagnosisAfterTheApproval_IsHandledWhenAReDiagnosisStarts()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss });
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.Adhd });
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, AddedKey, waiting: 2, handled: 0);

        // By a referral, as by a Supervisor who decides so.
        await StartAsync(w.Huda, w.Student);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, AddedKey, waiting: 0, handled: 2);
    }

    [Fact]
    public async Task SectionsLeftToReassign_AreHandledWithTheLastOneOfThatStudent()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await Factory.UserIdAsync("rami@masara.test");
        Guid[] salems =
        [
            Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId)), Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, w.MohamedId)),
        ];
        Guid[] others = [await RegisterAsync(w.Ahmed, Riyadh, "1800000045"), await RegisterAsync(w.Ahmed, Riyadh, "1800000046"), await RegisterAsync(w.Ahmed, Riyadh, "1800000047")];
        List<(Guid Diagnosis, Guid Section)> theirs = [];
        foreach (Guid student in others)
        {
            Guid diagnosis = await StartAsync(w.Huda, student);
            theirs.Add((diagnosis, Id(await PickAsync(w.Huda, diagnosis, w.Entries.Psychology, w.MohamedId))));
        }

        foreach (Guid student in (Guid[])[w.Student, .. others])
        {
            await RemoveMemberAsync(w.Huda, student, w.MohamedId);
        }

        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReassignKey, waiting: 4, handled: 0);

        await ReadAsync(TryAssignAsync(w.Huda, salems[0], ramiId));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReassignKey, waiting: 4, handled: 0);

        // All of them have the same link.
        await ReadAsync(TryAssignAsync(w.Huda, salems[1], null));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReassignKey, waiting: 3, handled: 1);
        Assert.Equal(w.Student, Assert.Single(await ToldAsync(reem, ReassignKey), n => !IsNull(n, "handledAt")).GetProperty("studentId").GetGuid());

        await AddMemberAsync(w.Huda, others[0], w.MohamedId);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReassignKey, waiting: 2, handled: 2);

        await ReadAsync(TrySignAsync(w.Huda, theirs[1].Section));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReassignKey, waiting: 1, handled: 3);

        await ReadAsync(TryCancelAsync(w.Huda, theirs[2].Diagnosis));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, ReassignKey, waiting: 0, handled: 4);
    }

    private static Task<JsonElement> DeclineAsync(HttpClient client, Guid referral) =>
        SendAsync(client, HttpMethod.Post, $"{ReferralUrl(referral)}/decline", new { reason = "لا حاجة." }, HttpStatusCode.OK);

    private static Task<JsonElement> UploadAsync(HttpClient guardian, Guid student) =>
        ReadAsync(guardian.UploadAsync($"{Diagnosis}/my-children/{student}/report-uploads", Pdf, "report.pdf"), HttpStatusCode.Created);

    private static Task<JsonElement> AcceptAsync(HttpClient client, JsonElement upload, Guid medicalDiagnosisId) => SendAsync(
        client, HttpMethod.Post, $"{Diagnosis}/report-uploads/{Id(upload)}/accept", new { kind = "Report", medicalDiagnosisId }, HttpStatusCode.OK);

    private static Task<JsonElement> ExpectAsync(HttpClient client, JsonElement record, string? expectedOn, bool notRequired = false) =>
        ReadAsync(SendVersionedAsync(client, HttpMethod.Put, $"{Diagnosis}/medical-diagnoses/{Id(record)}/report-expectation", new { expectedOn, notRequired }, null));

    private static async Task AttachAsync(HttpClient client, JsonElement record, string kind)
    {
        using MultipartFormDataContent form = new() { { new StringContent(kind), "kind" }, { new ByteArrayContent(Pdf), "file", "file.pdf" } };
        await ReadAsync(client.PostAsync(TestApi.Url($"{Diagnosis}/medical-diagnoses/{Id(record)}/files"), form), HttpStatusCode.Created);
    }

    private static Task<JsonElement> SetDueAsync(HttpClient client, Guid student, string? dueOn, uint? version) =>
        ReadAsync(SendVersionedAsync(client, HttpMethod.Put, $"{Diagnosis}/students/{student}/re-diagnosis-due-date", new { dueOn }, version));

    private static string ReferralUrl(Guid id) => $"{Diagnosis}/referrals/{id}";

    /// <summary>The Head Supervisor sends it, so every Supervisor of the branch is told.</summary>
    private static async Task<Guid> ReferAsync(DiagnosisWorld w, Guid student) => Id(await SendAsync(
        w.Layla, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = student, report = "لا يتابع الدرس." }, HttpStatusCode.Created));

    /// <summary>How many of what they were told still wait for them, and how many somebody dealt with. The unread list agrees.</summary>
    private static async Task AssertWaitingAsync(HttpClient client, string key, int waiting, int handled)
    {
        JsonElement[] told = await ToldAsync(client, key);
        Assert.Equal((waiting, handled), (told.Count(n => IsNull(n, "handledAt")), told.Count(n => !IsNull(n, "handledAt"))));
        JsonElement unread = await GetAsync(client, "/api/v1/notifications/me?unread=true&pageSize=100");
        Assert.Equal(waiting, unread.GetProperty("page").GetProperty("items").EnumerateArray().Count(n => Text(n, "templateKey") == key));
    }
}
