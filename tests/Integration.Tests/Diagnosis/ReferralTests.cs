using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Diagnosis;

/// <summary>
/// masara_docs issue 70: a care team member sends a referral, a Supervisor accepts or declines it, and accepting starts
/// the student's first educational diagnosis with its consent on file and the choice to tell the guardian. Mohamed is a
/// specialist in Riyadh, Huda a Supervisor there, Omar a Supervisor in Jeddah, Layla the Head Supervisor.
/// </summary>
public sealed class ReferralTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Supervisor = "branch_special_education_supervisor";
    private const string HeadSupervisor = "special_education_supervisor";
    private const string Students = "/api/v1/students";
    private const string Referrals = "/api/v1/diagnosis/referrals";
    private const string Diagnoses = "/api/v1/diagnosis/educational-diagnoses";
    private const string Report = "لا يتابع الدرس مع زملائه منذ بداية الفصل.";
    private const string Reason = "يحتاج إلى متابعة صفية أولاً.";
    private const string NotFoundCode = "diagnosis.referrals.not_found";
    private const string StartedKey = "diagnosis.educational_diagnosis_started";

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 consent");

    [Fact]
    public async Task ASpecialist_SendsAReferralForAnApplicant_AndTheBranchSupervisorSeesTheReportAndTheSender()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000001");
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);

        JsonElement sent = await SendReferralAsync(mohamed, student);

        Assert.Equal("Submitted", Text(sent, "state"));
        Assert.Equal("Applicant", Text(sent.GetProperty("student"), "status"));
        Assert.False(sent.GetProperty("canDecide").GetBoolean());

        JsonElement listed = Assert.Single(await ItemsAsync(huda, $"{Referrals}?state=Submitted"));
        Assert.Equal(Id(sent), Id(listed));
        Assert.Equal(Report, Text(listed, "report"));
        Assert.Equal(await Factory.UserIdAsync(ApiFactory.Mohamed), Id(listed.GetProperty("sentBy")));
        Assert.Equal(student, Id(listed.GetProperty("student")));
        Assert.True(listed.GetProperty("canDecide").GetBoolean());
        Assert.Equal(Report, Text(await GetAsync(huda, $"{Referrals}/{Id(sent)}"), "report"));

        await DrainOutboxAsync();
        JsonElement told = Assert.Single(await NotificationsAsync(huda, "diagnosis.referral_submitted"));
        Assert.Equal($"/diagnosis/referrals/{Id(sent)}", Text(told, "link"));
        Assert.DoesNotContain(Report, Text(told, "bodyAr"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASupervisorWhoSendsAReferral_IsNotToldOfIt_AndTheOthersOfTheBranchAre()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000001");
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        using HttpClient reem = await UserAsync(ahmed, "reem", Supervisor, Riyadh);

        JsonElement sent = await SendReferralAsync(huda, student);

        await DrainOutboxAsync();
        Assert.Equal($"/diagnosis/referrals/{Id(sent)}", Text(Assert.Single(await NotificationsAsync(reem, "diagnosis.referral_submitted")), "link"));
        Assert.Empty(await NotificationsAsync(huda, "diagnosis.referral_submitted"));
    }

    [Fact]
    public async Task ATeacher_SendsAReferralForAnEnrolledStudent()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld world = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000002");
        await EnrolAsync(ahmed, world, student);
        using HttpClient noura = await world.NouraAsync(Factory, Riyadh);

        JsonElement sent = await SendReferralAsync(noura, student);

        Assert.Equal("Submitted", Text(sent, "state"));
        Assert.Equal("Active", Text(sent.GetProperty("student"), "status"));
        Assert.Equal(Id(sent), Id(Assert.Single(await ItemsAsync(noura, $"{Referrals}/mine"))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task WithoutTheReport_TheReferralIsRefused(string? report)
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000003");
        using HttpClient mohamed = await MohamedAsync();

        HttpResponseMessage refused = await mohamed.PostAsJsonAsync(TestApi.Url(Referrals), new { studentId = student, report });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Empty(await ItemsAsync(mohamed, $"{Referrals}/mine"));
    }

    [Fact]
    public async Task AReferral_IsRefused_ForAStudentOfAnotherBranch_ForOneWhoLeft_AndFromAGuardian()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid inJeddah = await RegisterAsync(ahmed, Jeddah, "1800000004");
        Guid left = await RegisterAsync(ahmed, Riyadh, "1800000005");
        Guid child = await RegisterAsync(ahmed, Riyadh, "1800000006");
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/{left}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient guardian = await GuardianAsync("0580000006", "06");

        Assert.Equal("diagnosis.students.not_found", await PostCodeAsync(mohamed, Referrals, new { studentId = inJeddah, report = Report }));
        Assert.Equal("diagnosis.students.not_found", await PostCodeAsync(mohamed, Referrals, new { studentId = Guid.CreateVersion7(), report = Report }));
        Assert.Equal("diagnosis.referrals.student_left", await PostCodeAsync(mohamed, Referrals, new { studentId = left, report = Report }));
        Assert.Equal("diagnosis.students.not_found", await PostCodeAsync(guardian, Referrals, new { studentId = child, report = Report }));

        // Nor does the guardian learn that someone else sent one.
        JsonElement sent = await SendReferralAsync(mohamed, child);
        Assert.Empty(await ItemsAsync(guardian, Referrals));
        Assert.Equal(HttpStatusCode.NotFound, (await guardian.GetAsync(TestApi.Url($"{Referrals}/{Id(sent)}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync(TestApi.Url(Referrals))).StatusCode);
    }

    [Fact]
    public async Task ABranchManager_SendsAReferral_AndAnAdministratorOrAcademicCoordinatorIsRefused()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000029");
        using HttpClient admin = await AdminAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await UserAsync(ahmed, "coordinator", "academic_coordinator", Riyadh);

        foreach (HttpClient refused in new[] { admin, ahmed, coordinator })
        {
            Assert.Equal("diagnosis.students.not_found", await PostCodeAsync(refused, Referrals, new { studentId = student, report = Report }));
        }

        Assert.Equal("Submitted", Text(await SendReferralAsync(sara, student), "state"));

        // An administrator who also works as a specialist sends one in that role.
        Guid specialist = await Factory.RoleIdAsync("specialist");
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, await Factory.UserIdAsync(ApiFactory.AdminEmail), specialist, Riyadh)).StatusCode);
        Assert.Equal("Submitted", Text(await SendReferralAsync(admin, student), "state"));
    }

    [Fact]
    public async Task ASupervisorAccepts_AndTheFirstEducationalDiagnosisStarts()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000007");
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        Guid referral = Id(await SendReferralAsync(mohamed, student));

        JsonElement accepted = await PostAsync(huda, $"{Referrals}/{referral}/accept");

        Assert.Equal("Accepted", Text(accepted, "state"));
        Guid hudaId = await Factory.UserIdAsync("huda@masara.test");
        Assert.Equal(hudaId, Id(accepted.GetProperty("decidedBy")));
        JsonElement diagnosis = await GetAsync(huda, $"{Diagnoses}/{accepted.GetProperty("educationalDiagnosisId").GetGuid()}");
        Assert.Equal("FirstDiagnosis", Text(diagnosis, "purpose"));
        Assert.Equal("InProgress", Text(diagnosis, "state"));
        Assert.Equal(student, Id(diagnosis.GetProperty("student")));
        Assert.Equal(referral, diagnosis.GetProperty("referralId").GetGuid());
        Assert.Equal(hudaId, Id(diagnosis.GetProperty("startedBy")));

        // The sender sees the state and is told; the diagnosis itself is the Supervisor's.
        JsonElement mine = await GetAsync(mohamed, $"{Referrals}/{referral}");
        Assert.Equal("Accepted", Text(mine, "state"));
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("educationalDiagnosisId").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.GetAsync(TestApi.Url($"{Diagnoses}/{Id(diagnosis)}"))).StatusCode);
        await DrainOutboxAsync();
        Assert.Single(await NotificationsAsync(mohamed, "diagnosis.referral_accepted"));

        // One diagnosis in progress at a time.
        Guid second = Id(await SendReferralAsync(mohamed, student));
        Assert.Equal("diagnosis.educational_diagnoses.already_open", await PostCodeAsync(huda, $"{Referrals}/{second}/accept"));
        Assert.Equal("Submitted", Text(await GetAsync(huda, $"{Referrals}/{second}"), "state"));
    }

    [Fact]
    public async Task ASupervisorDeclinesWithAReason_NoDiagnosisStarts_AndTheSenderReadsTheReason()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000008");
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        Guid referral = Id(await SendReferralAsync(mohamed, student));

        foreach (string? empty in new[] { null, "", "  " })
        {
            HttpResponseMessage refused = await huda.PostAsJsonAsync(TestApi.Url($"{Referrals}/{referral}/decline"), new { reason = empty });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Equal("Submitted", Text(await GetAsync(mohamed, $"{Referrals}/{referral}"), "state"));
        await PostAsync(huda, $"{Referrals}/{referral}/decline", new { reason = Reason });

        JsonElement mine = Assert.Single(await ItemsAsync(mohamed, $"{Referrals}/mine?state=declined"));
        Assert.Equal("Declined", Text(mine, "state"));
        Assert.Equal(Reason, Text(mine, "declineReason"));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from diagnosis.educational_diagnoses"));
        await DrainOutboxAsync();
        JsonElement told = Assert.Single(await NotificationsAsync(mohamed, "diagnosis.referral_declined"));
        Assert.DoesNotContain(Reason, Text(told, "bodyAr"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADecidedReferral_IsNotDecidedAgain_AndIsNeverDeleted()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        Guid accepted = Id(await SendReferralAsync(mohamed, await RegisterAsync(ahmed, Riyadh, "1800000009")));
        Guid declined = Id(await SendReferralAsync(mohamed, await RegisterAsync(ahmed, Riyadh, "1800000010")));
        await PostAsync(huda, $"{Referrals}/{accepted}/accept");
        await PostAsync(huda, $"{Referrals}/{declined}/decline", new { reason = Reason });

        foreach ((Guid referral, string state) in new[] { (accepted, "Accepted"), (declined, "Declined") })
        {
            Assert.Equal("diagnosis.referrals.already_decided", await PostCodeAsync(huda, $"{Referrals}/{referral}/accept"));
            Assert.Equal("diagnosis.referrals.already_decided", await PostCodeAsync(huda, $"{Referrals}/{referral}/decline", new { reason = "Other" }));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await ahmed.DeleteAsync(TestApi.Url($"{Referrals}/{referral}"))).StatusCode);
            JsonElement now = await GetAsync(huda, $"{Referrals}/{referral}");
            Assert.Equal(state, Text(now, "state"));
            Assert.False(now.GetProperty("canDecide").GetBoolean());
        }

        Assert.Equal(Reason, Text(await GetAsync(huda, $"{Referrals}/{declined}"), "declineReason"));
    }

    [Fact]
    public async Task ASupervisorOfAnotherBranch_NeitherSeesNorDecides_UntilTheStudentMovesThere()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld world = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000011");
        await EnrolAsync(ahmed, world, student);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        using HttpClient omar = await UserAsync(ahmed, "omar", Supervisor, Jeddah);
        Guid referral = Id(await SendReferralAsync(mohamed, student));

        await AssertHiddenAsync(omar, referral);
        Assert.Single(await ItemsAsync(huda, Referrals));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = world.G1, groupId = world.GroupJ }, HttpStatusCode.OK);

        await AssertHiddenAsync(huda, referral);
        Assert.Equal("Submitted", Text(await GetAsync(mohamed, $"{Referrals}/{referral}"), "state"));
        Assert.Equal("Accepted", Text(await PostAsync(omar, $"{Referrals}/{referral}/accept"), "state"));
    }

    [Fact]
    public async Task TheHeadSupervisor_AcceptsAndDeclinesInAnyBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await UserAsync(ahmed, "layla", HeadSupervisor);
        Guid riyadh = Id(await SendReferralAsync(layla, await RegisterAsync(ahmed, Riyadh, "1800000012")));
        Guid jeddah = Id(await SendReferralAsync(layla, await RegisterAsync(ahmed, Jeddah, "1800000013")));

        Assert.Equal(2, (await ItemsAsync(layla, Referrals)).Length);
        Assert.Equal(jeddah, Id(Assert.Single(await ItemsAsync(layla, $"{Referrals}?branchId={Jeddah}"))));
        Assert.Equal("Accepted", Text(await PostAsync(layla, $"{Referrals}/{riyadh}/accept"), "state"));
        Assert.Equal("Declined", Text(await PostAsync(layla, $"{Referrals}/{jeddah}/decline", new { reason = Reason }), "state"));
    }

    [Fact]
    public async Task ATeacherOrSpecialist_CannotAcceptOrDecline()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000014");
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient teacher = await UserAsync(ahmed, "teacher", "teacher", Riyadh);
        using HttpClient sara = await SaraAsync();
        Guid bySpecialist = Id(await SendReferralAsync(mohamed, student));
        Guid byTeacher = Id(await SendReferralAsync(teacher, student));

        // The sender sees the referral, so the answer says why; to anyone else it does not exist.
        foreach ((HttpClient sender, Guid own, Guid other) in new[] { (mohamed, bySpecialist, byTeacher), (teacher, byTeacher, bySpecialist) })
        {
            HttpResponseMessage accept = await sender.PostAsync(TestApi.Url($"{Referrals}/{own}/accept"), null);
            Assert.Equal(HttpStatusCode.Forbidden, accept.StatusCode);
            Assert.Equal("diagnosis.referrals.supervisor_only", await accept.CodeAsync());
            Assert.Equal("diagnosis.referrals.supervisor_only", await PostCodeAsync(sender, $"{Referrals}/{own}/decline", new { reason = Reason }));
            await AssertHiddenAsync(sender, other);
        }

        // The Branch Manager reads everything of the student's diagnosis and decides nothing.
        Assert.Equal(Report, Text(await GetAsync(sara, $"{Referrals}/{bySpecialist}"), "report"));
        Assert.Equal("diagnosis.referrals.supervisor_only", await PostCodeAsync(sara, $"{Referrals}/{bySpecialist}/accept"));
        Assert.Equal("diagnosis.referrals.supervisor_only", await PostCodeAsync(sara, $"{Referrals}/{bySpecialist}/decline", new { reason = Reason }));
        Assert.Equal("Submitted", Text(await GetAsync(mohamed, $"{Referrals}/{bySpecialist}"), "state"));
    }

    [Fact]
    public async Task ThereIsNoSuspectedDiagnosis_OnlyTheReferral()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000015");

        JsonElement catalog = await GetAsync(ahmed, "/api/v1/identity/permissions");
        string[] diagnosis = [.. catalog.GetProperty("modules").EnumerateArray()
            .SelectMany(m => m.GetProperty("groups").EnumerateArray())
            .SelectMany(g => g.GetProperty("permissions").EnumerateArray())
            .Select(p => Text(p, "code")).Where(c => c.StartsWith("diagnosis.", StringComparison.Ordinal))];
        Assert.Equal(["diagnosis.items.edit", "diagnosis.referrals.send"], diagnosis.Order(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound,
            (await ahmed.PostAsJsonAsync(TestApi.Url($"/api/v1/diagnosis/students/{student}/diagnoses"), new { status = "Suspected" })).StatusCode);

        using HttpClient mohamed = await MohamedAsync();
        JsonElement sent = await SchoolWorld.SendAsync(mohamed, HttpMethod.Post, Referrals,
            new { studentId = student, report = Report, suspectedDiagnosis = "ADHD" }, HttpStatusCode.Created);
        Assert.DoesNotContain("ADHD", sent.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConsentOnFile_IsOptional_AndASupervisorSavesItsDateAndAttachment()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        using HttpClient omar = await UserAsync(ahmed, "omar", Supervisor, Jeddah);
        string url = await StartDiagnosisAsync(ahmed, huda, "1800000016");

        // Without it the diagnosis runs and its next step is open.
        JsonElement before = await GetAsync(huda, url);
        Assert.Equal(JsonValueKind.Null, before.GetProperty("consent").ValueKind);
        Assert.Equal("InProgress", Text(before, "state"));
        Assert.Equal("diagnosis.consent.not_found", await (await huda.GetAsync(TestApi.Url($"{url}/consent/file"))).CodeAsync());
        await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{url}/tell-guardian", new { tellGuardian = false }, HttpStatusCode.OK);

        Assert.Equal(HttpStatusCode.BadRequest, (await SaveConsentAsync(huda, url, null, Pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SaveConsentAsync(huda, url, "2026-10-01", null)).StatusCode);
        Assert.Equal("diagnosis.consent.file_type", await (await SaveConsentAsync(huda, url, "2026-10-01", "plain text"u8.ToArray())).CodeAsync());
        Assert.Equal("diagnosis.consent.file_too_large", await (await SaveConsentAsync(huda, url, "2026-10-01", new byte[10 * 1024 * 1024 + 1])).CodeAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await SaveConsentAsync(omar, url, "2026-10-01", Pdf)).StatusCode);

        HttpResponseMessage saved = await SaveConsentAsync(huda, url, "2026-10-01", Pdf);
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        JsonElement consent = (await GetAsync(huda, url)).GetProperty("consent");
        Assert.Equal("2026-10-01", Text(consent, "consentDate"));
        Assert.Equal("consent.pdf", Text(consent, "fileName"));
        Assert.Equal("application/pdf", Text(consent, "contentType"));
        Assert.Equal(await Factory.UserIdAsync("huda@masara.test"), Id(consent.GetProperty("recordedBy")));
        Assert.Equal(Pdf, await (await huda.GetAsync(TestApi.Url($"{url}/consent/file"))).Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await omar.GetAsync(TestApi.Url($"{url}/consent/file"))).StatusCode);

        // Saving again corrects the record.
        Assert.Equal(HttpStatusCode.OK, (await SaveConsentAsync(huda, url, "2026-10-02", Pdf)).StatusCode);
        Assert.Equal("2026-10-02", Text((await GetAsync(huda, url)).GetProperty("consent"), "consentDate"));
    }

    [Fact]
    public async Task TheGuardianIsTold_OnlyWhenTheSupervisorChoosesYes_AndOnlyThatADiagnosisStarted()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        string url = await StartDiagnosisAsync(ahmed, huda, "1800000017");
        using HttpClient guardian = await GuardianAsync("0580000017", "17");
        await DrainOutboxAsync();
        Factory.Console.Clear();

        // Not chosen yet, then "no": nothing is sent, on any channel.
        Assert.Equal(JsonValueKind.Null, (await GetAsync(huda, url)).GetProperty("tellGuardian").ValueKind);
        Assert.Empty(await NotificationsAsync(guardian, StartedKey));
        Assert.Equal(HttpStatusCode.BadRequest, (await huda.PutAsJsonAsync(TestApi.Url($"{url}/tell-guardian"), new { })).StatusCode);
        JsonElement no = await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{url}/tell-guardian", new { tellGuardian = false }, HttpStatusCode.OK);
        Assert.False(no.GetProperty("tellGuardian").GetBoolean());
        await DrainOutboxAsync();
        Assert.Empty(await NotificationsAsync(guardian, StartedKey));
        Assert.Empty(Factory.Console.Lines);

        JsonElement yes = await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{url}/tell-guardian", new { tellGuardian = true }, HttpStatusCode.OK);
        Assert.Equal(await Factory.UserIdAsync("huda@masara.test"), Id(yes.GetProperty("tellGuardianBy")));
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await NotificationsAsync(guardian, StartedKey));
        string link = $"/my-children/{Id(yes.GetProperty("student"))}";
        Assert.Equal("بدأ التشخيص التربوي للطالب سالم خالد محمد التجريبي.", Text(told, "bodyAr"));
        Assert.Equal(link, Text(told, "link"));

        // The main channel (SMS) carries the link and nothing about the child or the diagnosis.
        string line = Assert.Single(Factory.Console.Lines);
        Assert.Contains("Sms to +9665******17", line, StringComparison.Ordinal);
        Assert.EndsWith($"| مسارة | http://localhost:4200{link}", line.TrimEnd(), StringComparison.Ordinal);

        // Told once.
        Assert.Equal("diagnosis.educational_diagnoses.guardian_already_told",
            await (await huda.PutAsJsonAsync(TestApi.Url($"{url}/tell-guardian"), new { tellGuardian = true })).CodeAsync());
    }

    [Fact]
    public async Task TheHistory_NamesWhoSentAcceptedAndDeclined()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        using HttpClient layla = await UserAsync(ahmed, "layla", HeadSupervisor);
        Guid accepted = Id(await SendReferralAsync(mohamed, await RegisterAsync(ahmed, Riyadh, "1800000018")));
        Guid declined = Id(await SendReferralAsync(mohamed, await RegisterAsync(ahmed, Riyadh, "1800000019")));
        Guid diagnosis = (await PostAsync(huda, $"{Referrals}/{accepted}/accept")).GetProperty("educationalDiagnosisId").GetGuid();
        await PostAsync(layla, $"{Referrals}/{declined}/decline", new { reason = Reason });

        Assert.Equal([("Create", ApiFactory.Mohamed), ("Update", "huda@masara.test")], await HistoryAsync(ahmed, "Referral", accepted));
        Assert.Equal([("Create", ApiFactory.Mohamed), ("Update", "layla@masara.test")], await HistoryAsync(ahmed, "Referral", declined));
        Assert.Equal([("Create", "huda@masara.test")], await HistoryAsync(ahmed, "EducationalDiagnosis", diagnosis));
    }

    [Fact]
    public async Task TheAuditLog_NamesWhoAndWhat_WithoutTheReportTheReasonOrTheConsentFile()
    {
        const string report = "Cannot follow the lesson";
        const string reason = "Follow up in class first";
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000020");
        Guid referral = Id(await SchoolWorld.SendAsync(mohamed, HttpMethod.Post, Referrals, new { studentId = student, report }, HttpStatusCode.Created));
        await PostAsync(huda, $"{Referrals}/{referral}/decline", new { reason });
        string url = await StartDiagnosisAsync(ahmed, huda, "1800000021");
        Assert.Equal(HttpStatusCode.OK, (await SaveConsentAsync(huda, url, "2026-10-01", Pdf)).StatusCode);
        string key = await Factory.ScalarAsync<string>("select \"StorageKey\" from diagnosis.consents_on_file");

        JsonElement[] entries = await ItemsAsync(ahmed, $"/api/v1/audit?entity=Referral&entityId={referral}");
        JsonElement created = entries.Single(e => Text(e, "action") == "Create");
        JsonElement decided = entries.Single(e => Text(e, "action") == "Update");
        Assert.Equal(ApiFactory.Mohamed, Text(created, "userEmail"));
        Assert.Equal("huda@masara.test", Text(decided, "userEmail"));
        Assert.Equal("***", Text(created.GetProperty("newValues"), "Report"));
        Assert.Equal("***", Text(decided.GetProperty("newValues"), "DeclineReason"));
        Assert.NotEqual(decided.GetProperty("oldValues").GetProperty("State").GetRawText(), decided.GetProperty("newValues").GetProperty("State").GetRawText());

        JsonElement consent = Assert.Single(await ItemsAsync(ahmed, $"/api/v1/audit?entity=ConsentOnFile&entityId={url[(url.LastIndexOf('/') + 1)..]}"));
        Assert.Equal("huda@masara.test", Text(consent, "userEmail"));
        Assert.Equal("***", Text(consent.GetProperty("newValues"), "FileName"));
        Assert.Equal("***", Text(consent.GetProperty("newValues"), "StorageKey"));

        string everything = string.Concat([.. entries.Select(e => e.GetRawText()), consent.GetRawText()]);
        Assert.All(new[] { report, reason, "consent.pdf", key }, secret => Assert.DoesNotContain(secret, everything, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStudentWhoLeftAfterTheReferral_IsNotAccepted_AndTheReferralCanStillBeDeclined()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000022");
        Guid referral = Id(await SendReferralAsync(mohamed, student));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/{student}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);

        HttpResponseMessage refused = await huda.PostAsync(TestApi.Url($"{Referrals}/{referral}/accept"), null);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("diagnosis.referrals.student_left", await refused.CodeAsync());
        Assert.Equal("Submitted", Text(await GetAsync(huda, $"{Referrals}/{referral}"), "state"));
        Assert.Equal("Declined", Text(await PostAsync(huda, $"{Referrals}/{referral}/decline", new { reason = Reason }), "state"));
    }

    [Fact]
    public async Task TwoReferralsOfOneStudent_AcceptedAtOnce_TheSecondIsToldThatADiagnosisIsOpen()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        Guid student = await RegisterAsync(ahmed, Riyadh, "1800000023");
        Guid first = Id(await SendReferralAsync(mohamed, student));
        Guid second = Id(await SendReferralAsync(mohamed, student));

        // The first acceptance is held just before its commit, so the second passes the check and waits on the index.
        HttpResponseMessage refused = await Factory.SendWhileAnotherCommitsAsync(
            """
            insert into diagnosis.educational_diagnoses ("Id", "StudentId", "ReferralId", "Purpose", "State", "StartedBy", "StartedAt")
            values (gen_random_uuid(), @student, @referral, 'FirstDiagnosis', 'InProgress', gen_random_uuid(), now())
            """,
            [("student", student), ("referral", first)],
            () => huda.PostAsync(TestApi.Url($"{Referrals}/{second}/accept"), null));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("diagnosis.educational_diagnoses.already_open", await refused.CodeAsync());
        Assert.Equal("Submitted", Text(await GetAsync(huda, $"{Referrals}/{second}"), "state"));
    }

    [Fact]
    public async Task ASupervisorWithAStaleVersion_NeitherReplacesTheConsentNorChoosesForTheGuardian()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient huda = await UserAsync(ahmed, "huda", Supervisor, Riyadh);
        using HttpClient layla = await UserAsync(ahmed, "layla", HeadSupervisor);
        string url = await StartDiagnosisAsync(ahmed, huda, "1800000024");
        HttpResponseMessage opened = await layla.GetAsync(TestApi.Url(url));
        string stale = opened.Headers.ETag!.Tag;
        Assert.Equal($"\"{(await opened.ReadAsync<JsonElement>()).GetProperty("version").GetUInt32()}\"", stale);

        // Each save, the first and the replacement, gives the diagnosis a new version, and the answer carries it.
        HttpResponseMessage first = await SaveConsentAsync(huda, url, "2026-10-01", Pdf, stale);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        string afterFirst = first.Headers.ETag!.Tag;
        Assert.NotEqual(stale, afterFirst);
        HttpResponseMessage replaced = await SaveConsentAsync(huda, url, "2026-10-02", Pdf, afterFirst);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        string current = replaced.Headers.ETag!.Tag;
        Assert.NotEqual(afterFirst, current);
        Assert.Equal(current, (await layla.GetAsync(TestApi.Url(url))).Headers.ETag!.Tag);

        foreach (string old in new[] { stale, afterFirst })
        {
            HttpResponseMessage consent = await SaveConsentAsync(layla, url, "2026-11-11", Pdf, old);
            Assert.Equal(HttpStatusCode.Conflict, consent.StatusCode);
            Assert.Equal("common.concurrency_conflict", await consent.CodeAsync());
            HttpResponseMessage choice = await ChooseAsync(layla, url, old);
            Assert.Equal(HttpStatusCode.Conflict, choice.StatusCode);
            Assert.Equal("common.concurrency_conflict", await choice.CodeAsync());
        }

        JsonElement now = await GetAsync(layla, url);
        Assert.Equal("2026-10-02", Text(now.GetProperty("consent"), "consentDate"));
        Assert.Equal(JsonValueKind.Null, now.GetProperty("tellGuardian").ValueKind);
        HttpResponseMessage chosen = await ChooseAsync(layla, url, current);
        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);
        Assert.NotEqual(current, chosen.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task ASupervisorOfTwoBranches_ListsTheReferralsOfBoth_AndOfNoOther()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh, Dammam);
        using HttpClient layla = await UserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient huda = await SignInNewUserAsync("huda", Riyadh);
        Guid riyadh = Id(await SendReferralAsync(layla, await RegisterAsync(ahmed, Riyadh, "1800000025")));
        Guid riyadhToo = Id(await SendReferralAsync(layla, await RegisterAsync(ahmed, Riyadh, "1800000026")));
        Guid dammam = Id(await SendReferralAsync(layla, await RegisterAsync(ahmed, Dammam, "1800000027")));
        Guid jeddah = Id(await SendReferralAsync(layla, await RegisterAsync(ahmed, Jeddah, "1800000028")));

        Assert.Equal(new[] { riyadh, riyadhToo, dammam }.Order(), (await ItemsAsync(huda, Referrals)).Select(Id).Order());
        Assert.Equal(dammam, Id(Assert.Single(await ItemsAsync(huda, $"{Referrals}?branchId={Dammam}"))));
        Assert.Empty(await ItemsAsync(huda, $"{Referrals}?branchId={Jeddah}"));
        await AssertHiddenAsync(huda, jeddah);
    }

    private static async Task<HttpResponseMessage> ChooseAsync(HttpClient client, string url, string version)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{url}/tell-guardian")) { Content = JsonContent.Create(new { tellGuardian = false }) };
        request.Headers.TryAddWithoutValidation("If-Match", version);
        return await client.SendAsync(request);
    }

    private Task<HttpClient> MohamedAsync() => Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

    private async Task<HttpClient> UserAsync(HttpClient ahmed, string name, string role, Guid? branch = null)
    {
        await CreateUserAsync(ahmed, name, role, branch is { } id ? [id] : []);
        return await SignInNewUserAsync(name, branch);
    }

    private async Task<HttpClient> GuardianAsync(string phone, string lastTwo)
    {
        const string auth = "/api/v1/identity/auth/login/phone";
        HttpClient client = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(TestApi.Url($"{auth}/code"), new { phone })).StatusCode);
        string code = await Factory.Console.WaitForCodeAsync(lastTwo);
        JsonElement session = await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{auth}/verify", new { phone, code }, HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Text(session, "accessToken"));
        return client;
    }

    private static async Task<Guid> RegisterAsync(HttpClient client, Guid branch, string idNumber) =>
        Id(await StudentFileTests.RegisterWithGuardianAsync(client, branch, await StudentFileTests.SaudiAsync(client), idNumber));

    private static Task<JsonElement> EnrolAsync(HttpClient client, SchoolWorld world, Guid student) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = world.Year, gradeId = world.G1, groupId = world.GroupA }, HttpStatusCode.Created);

    private static Task<JsonElement> SendReferralAsync(HttpClient sender, Guid student) =>
        SchoolWorld.SendAsync(sender, HttpMethod.Post, Referrals, new { studentId = student, report = Report }, HttpStatusCode.Created);

    /// <summary>A student in Riyadh whose referral Huda accepted; the address of the diagnosis.</summary>
    private async Task<string> StartDiagnosisAsync(HttpClient ahmed, HttpClient huda, string idNumber)
    {
        Guid referral = Id(await SendReferralAsync(huda, await RegisterAsync(ahmed, Riyadh, idNumber)));
        return $"{Diagnoses}/{(await PostAsync(huda, $"{Referrals}/{referral}/accept")).GetProperty("educationalDiagnosisId").GetGuid()}";
    }

    private static async Task<HttpResponseMessage> SaveConsentAsync(HttpClient client, string url, string? date, byte[]? file, string? version = null)
    {
        using MultipartFormDataContent form = [];
        if (date is not null)
        {
            form.Add(new StringContent(date), "consentDate");
        }

        if (file is not null)
        {
            form.Add(new ByteArrayContent(file), "file", "consent.pdf");
        }

        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{url}/consent")) { Content = form };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", version);
        }

        return await client.SendAsync(request);
    }

    private static async Task AssertHiddenAsync(HttpClient client, Guid referral)
    {
        Assert.DoesNotContain(await ItemsAsync(client, Referrals), r => Id(r) == referral);
        Assert.Equal(NotFoundCode, await (await client.GetAsync(TestApi.Url($"{Referrals}/{referral}"))).CodeAsync());
        Assert.Equal(NotFoundCode, await PostCodeAsync(client, $"{Referrals}/{referral}/accept"));
        Assert.Equal(NotFoundCode, await PostCodeAsync(client, $"{Referrals}/{referral}/decline", new { reason = Reason }));
    }

    private async Task DrainOutboxAsync()
    {
        for (int i = 0; i < 20; i++)
        {
            await Factory.ProcessOutboxAsync();
            if (await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where processed_utc is null") == 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new InvalidOperationException("The outbox was not delivered.");
    }

    private static async Task<JsonElement[]> NotificationsAsync(HttpClient client, string key) =>
        [.. (await GetAsync(client, "/api/v1/notifications/me")).GetProperty("page").GetProperty("items").EnumerateArray()
            .Where(n => Text(n, "templateKey") == key)];

    private static async Task<(string Action, string User)[]> HistoryAsync(HttpClient client, string entity, Guid id) =>
        [.. (await ItemsAsync(client, $"/api/v1/audit?entity={entity}&entityId={id}"))
            .Select(r => (Text(r, "action"), Text(r, "userEmail"))).OrderBy(r => r.Item1, StringComparer.Ordinal)];

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string url) =>
        [.. (await GetAsync(client, url)).GetProperty("items").EnumerateArray()];

    private static Task<JsonElement> GetAsync(HttpClient client, string url) => SchoolWorld.SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    private static Task<JsonElement> PostAsync(HttpClient client, string url, object? body = null) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, url, body, HttpStatusCode.OK);

    private static async Task<string?> PostCodeAsync(HttpClient client, string url, object? body = null) =>
        await (await client.PostAsync(TestApi.Url(url), body is null ? null : JsonContent.Create(body))).CodeAsync();

    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    private static string Text(JsonElement item, string property) => item.GetProperty(property).GetString()!;
}
