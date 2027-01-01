using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>A suspended student has not left, and the guardians are kept out through this student until it is lifted. Sara manages Riyadh and Ahmed is
/// the Organization Administrator. All values are made up.</summary>
public sealed class SuspensionTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private const string Auth = "/api/v1/identity/auth";
    private const string Mine = "/api/v1/notifications/me";
    private const string Reason = "بانتظار مراجعة الأسرة للإدارة";
    private const string FatherPassword = "Father#2026-pass";
    private const string Paused = "auth.guardian_access_paused";
    private const string HoldStudent = "select 1 from students.students where \"Id\" = @id for update";
    private const string HoldKey = "select pg_advisory_xact_lock(@key)";

    // ---------------------------------------------------------------- who, from which status, and the history

    [Fact]
    public async Task TheBranchManagerAndTheOrganizationAdministrator_SuspendAndLift_AndTheHistorySaysWhoWhenAndWhy()
    {
        using HttpClient sara = await SaraAsync();
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await ActiveAsync(sara, "1900000001");
        DateTimeOffset before = Factory.Clock.GetUtcNow();

        JsonElement suspended = await OkAsync(SuspendAsync(sara, student, $"  {Reason} "));
        Assert.Equal(("Suspended", JsonValueKind.Null), (Text(suspended, "status"), suspended.GetProperty("leftAt").ValueKind));
        JsonElement open = Assert.Single(await HistoryAsync(ahmed, student));
        Assert.Equal(Reason, Text(open, "reason"));
        Assert.InRange(open.GetProperty("suspendedAt").GetDateTimeOffset(), before.AddSeconds(-1), before.AddMinutes(1));
        Assert.Equal([(await NameAsync(ApiFactory.Sara), "nobody")], await WhoAsync(ahmed, student));
        Assert.Equal(JsonValueKind.Null, open.GetProperty("endedAt").ValueKind);

        Assert.Equal("Active", Text(await OkAsync(LiftAsync(ahmed, student)), "status"));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await OkAsync(SuspendAsync(ahmed, student, "سبب آخر"));
        JsonElement[] history = await HistoryAsync(ahmed, student);
        Assert.Equal(["سبب آخر", Reason], history.Select(h => Text(h, "reason")));
        Assert.Equal(await NameAsync(ApiFactory.Ahmed), (await WhoAsync(ahmed, student))[1].Lifted);
        Assert.NotEqual(JsonValueKind.Null, history[1].GetProperty("endedAt").ValueKind);
    }

    /// <summary>The same rule as in the history of the student.</summary>
    [Fact]
    public async Task WhoSuspendedAndLifted_IsToldOfWhoWorksInTheBranchNow_AndOfWhomTheReaderCanOpen()
    {
        using HttpClient sara = await SaraAsync();
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient supervisor = await StaffAsync(ahmed, "supervisor", "branch_special_education_supervisor", Riyadh);
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        await Factory.SetNameEnAsync(ApiFactory.Ahmed, "Ahmed in English");
        await Factory.SetNameEnAsync(ApiFactory.Sara, "Sara in English");
        (string byAhmed, string bySara) = (await NameAsync(ApiFactory.Ahmed), await NameAsync(ApiFactory.Sara));
        Guid student = await ActiveAsync(ahmed, "1900000004");
        await OkAsync(SuspendAsync(ahmed, student));
        await OkAsync(LiftAsync(sara, student));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await OkAsync(SuspendAsync(sara, student));

        foreach (HttpClient colleague in new[] { supervisor, sara })
        {
            Assert.Equal([(bySara, "nobody"), ("hidden", bySara)], await WhoAsync(colleague, student));
        }

        await Factory.ExecuteAsync("delete from identity.user_role_assignments where \"UserId\" = @sara", ("sara", await Factory.UserIdAsync(ApiFactory.Sara)));

        Assert.Equal([("hidden", "nobody"), ("hidden", "hidden")], await WhoAsync(supervisor, student));
        foreach (HttpClient reader in new[] { layla, ahmed })
        {
            Assert.Equal([(bySara, "nobody"), (byAhmed, bySara)], await WhoAsync(reader, student));
        }
    }

    [Fact]
    public async Task WhoOnlyReads_IsForbidden_AStudentOfAnotherBranchDoesNotExist_AndAReasonIsNeeded()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Guid student = await ActiveAsync(ahmed, "1900000002");
        Guid inJeddah = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Jeddah, await StudentFileTests.SaudiAsync(ahmed), "1900000003")).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await SuspendAsync(mohamed, student)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await LiftAsync(mohamed, student)).StatusCode);
        Assert.Empty(await HistoryAsync(mohamed, student));
        await RefusedAsync(HttpStatusCode.NotFound, "students.students.not_found", SuspendAsync(sara, inJeddah));
        await RefusedAsync(HttpStatusCode.NotFound, "students.students.not_found", LiftAsync(sara, inJeddah));
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"{Students}/{inJeddah}/suspensions"))).StatusCode);
        foreach (string? reason in new[] { null, " ", new string('س', 501) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await SuspendAsync(sara, student, reason)).StatusCode);
        }

        Assert.Equal("Active", await StatusAsync(sara, student));
    }

    [Fact]
    public async Task OnlyAnActiveStudentIsSuspended_AndOnlyASuspendedOneIsLifted()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1900000004");
        await RefusedAsync(HttpStatusCode.Conflict, "students.suspension.not_active", SuspendAsync(sara, student));
        await SetStatusAsync(sara, student, "Withdrawn");
        await RefusedAsync(HttpStatusCode.Conflict, "students.suspension.not_active", SuspendAsync(sara, student));

        await SetStatusAsync(sara, student, "Active");
        await RefusedAsync(HttpStatusCode.Conflict, "students.suspension.not_suspended", LiftAsync(sara, student));
        await OkAsync(SuspendAsync(sara, student));
        await RefusedAsync(HttpStatusCode.Conflict, "students.suspension.already_suspended", SuspendAsync(sara, student));
    }

    [Fact]
    public async Task TheStatusOfTheFile_NeitherSuspendsNorLifts()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000005");
        Assert.Equal(HttpStatusCode.BadRequest, (await PutStatusAsync(sara, student, "Suspended")).StatusCode);
        object registration = new
        {
            branchId = Riyadh,
            student = StudentFileTests.Student(await StudentFileTests.SaudiAsync(sara), "1900000006"),
            status = "Suspended",
            guardians = new[] { StudentFileTests.GuardianFor("1900000006") },
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await sara.PostAsJsonAsync(TestApi.Url(Students), registration)).StatusCode);

        await OkAsync(SuspendAsync(sara, student));
        foreach (string status in new[] { "Active", "Applicant" })
        {
            await RefusedAsync(HttpStatusCode.Conflict, "students.suspension.lift_first", PutStatusAsync(sara, student, status));
        }

        Assert.Equal("Suspended", await StatusAsync(sara, student));
    }

    /// <summary>The Administrative Staff manage the file and the enrolments, and may not lift a suspension.</summary>
    [Theory]
    [InlineData("status")]
    [InlineData("enrolment")]
    public async Task AStudentWhoLeavesAndComesBack_IsStillSuspended_AndTheGuardiansStayOut(string way)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient staff = await StaffAsync(ahmed, "salma", "administrative_staff", Riyadh);
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await ActiveAsync(ahmed, "1900000007");
        Guid enrolment = await EnrolAsync(ahmed, w, student, w.T1);
        (string email, string phone) = ContactOf("1900000007");
        using HttpClient father = await FirstSignInAsync(email, phone);
        await OkAsync(SuspendAsync(ahmed, student));
        Assert.Equal(HttpStatusCode.Forbidden, (await LiftAsync(staff, student)).StatusCode);

        await (way == "status" ? SetStatusAsync(staff, student, "Withdrawn")
            : SchoolWorld.SendAsync(staff, HttpMethod.Post, $"{Students}/enrolments/{enrolment}/withdraw", new { lastTermId = w.T1 }, HttpStatusCode.OK));
        JsonElement left = await ReadAsync(staff, student);
        Assert.Equal("Withdrawn", Text(left, "status"));
        Assert.NotEqual(JsonValueKind.Null, left.GetProperty("leftAt").ValueKind);
        Assert.Equal(HttpStatusCode.Unauthorized, (await EmailLoginAsync(email, FatherPassword)).StatusCode);

        await (way == "status" ? SetStatusAsync(staff, student, "Active") : EnrolAsync(staff, w, student));
        JsonElement back = await ReadAsync(staff, student);
        Assert.Equal(("Suspended", JsonValueKind.Null), (Text(back, "status"), back.GetProperty("leftAt").ValueKind));
        Assert.Equal(Paused, await (await EmailLoginAsync(email, FatherPassword)).CodeAsync());
        Assert.Equal(JsonValueKind.Null, Assert.Single(await HistoryAsync(staff, student)).GetProperty("endedAt").ValueKind);

        Assert.Equal("Active", Text(await OkAsync(LiftAsync(ahmed, student)), "status"));
        Assert.Equal(HttpStatusCode.OK, (await EmailLoginAsync(email, FatherPassword)).StatusCode);
        Assert.NotEqual(JsonValueKind.Null, Assert.Single(await HistoryAsync(staff, student)).GetProperty("endedAt").ValueKind);
    }

    [Fact]
    public async Task ItIsLiftedWhateverTheStatusIs_WhichStaysAsItIsOnceTheStudentLeft()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000022");
        await OkAsync(SuspendAsync(sara, student));
        foreach (string status in new[] { "Graduated", "Applicant" })
        {
            await SetStatusAsync(sara, student, status);
            Assert.Equal(JsonValueKind.Null, Assert.Single(await HistoryAsync(sara, student)).GetProperty("endedAt").ValueKind);
        }

        // An applicant again, and the guardians are still out.
        (string email, string phone) = ContactOf("1900000022");
        Assert.False(await Factory.ScalarAsync<bool>("select \"IsActive\" from identity.users where \"Id\" = @id", ("id", await FatherOfAsync(sara, student))));
        await SetStatusAsync(sara, student, "Graduated");

        Assert.Equal("Graduated", Text(await OkAsync(LiftAsync(sara, student)), "status"));
        await SetStatusAsync(sara, student, "Active");
        Assert.Equal("Active", await StatusAsync(sara, student));
        using HttpClient father = await FirstSignInAsync(email, phone, invitations: 2);
        Assert.Equal([student], await ChildrenAsync(father));
    }

    // ---------------------------------------------------------------- at the same moment

    [Fact]
    public async Task OfTwoWhoSuspendAtOnce_TheSecondIsRefused()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000008");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            HoldStudent, [("id", student)], () => SuspendAsync(sara, student), () => SuspendAsync(sara, student));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        await RefusedAsync(HttpStatusCode.Conflict, "students.suspension.already_suspended", Task.FromResult(responses[1]));
        Assert.Single(await HistoryAsync(sara, student));
    }

    [Fact]
    public async Task OfTwoWhoLiftAtOnce_TheSecondIsRefused()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000023");
        await OkAsync(SuspendAsync(sara, student));

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            HoldStudent, [("id", student)], () => LiftAsync(sara, student), () => LiftAsync(sara, student));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        await RefusedAsync(HttpStatusCode.Conflict, "students.suspension.not_suspended", Task.FromResult(responses[1]));
        Assert.Equal("Active", await StatusAsync(sara, student));
    }

    /// <summary>Whichever comes second goes by what the first one saved: nobody ends up Suspended without a suspension, nor Active with one.</summary>
    [Theory]
    [InlineData("Suspended", "Withdrawn", true, "Withdrawn")]
    [InlineData("Suspended", "Withdrawn", false, "Withdrawn")]
    [InlineData("Withdrawn", "Active", true, "Active")]
    [InlineData("Withdrawn", "Active", false, "Active")]
    public async Task ALiftAndAStatusAtOnce_ComeOneAfterTheOther(string from, string to, bool liftsFirst, string status)
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000024");
        await OkAsync(SuspendAsync(sara, student));
        if (from != "Suspended")
        {
            await SetStatusAsync(sara, student, from);
        }

        Func<Task<HttpResponseMessage>>[] both = [() => LiftAsync(sara, student), () => PutStatusAsync(sara, student, to)];
        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            HoldStudent, [("id", student)], liftsFirst ? both : [both[1], both[0]]);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(status, await StatusAsync(sara, student));
        Assert.NotEqual(JsonValueKind.Null, Assert.Single(await HistoryAsync(sara, student)).GetProperty("endedAt").ValueKind);
    }

    [Fact]
    public async Task AStudentEnrolledAgainWhileItIsLifted_IsActive()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await ActiveAsync(ahmed, "1900000025");
        await OkAsync(SuspendAsync(ahmed, student));
        await SetStatusAsync(ahmed, student, "Withdrawn");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(HoldStudent, [("id", student)],
            () => LiftAsync(ahmed, student),
            () => ahmed.PostAsJsonAsync(TestApi.Url($"{Students}/{student}/enrolments"), new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA }));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], responses.Select(r => r.StatusCode));
        Assert.Equal("Active", await StatusAsync(ahmed, student));
    }

    /// <summary>The guardian with the higher id is the primary one, whom the registration links first. The other command has the lock of the lower one by
    /// then, and both wait for the higher one.</summary>
    [Fact]
    public async Task ARegistrationAndASuspensionWithTheSameTwoGuardians_DoNotWaitForEachOther()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000026");
        Guid aunt = (await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000926", "0505550926", "aunt926@parents.test"), link = new { relation = "Aunt", hasAccess = true } }))
            .GetProperty("userId").GetGuid();
        Guid[] both = [.. (await SchoolWorld.SendAsync(sara, HttpMethod.Get, $"{Students}/{student}/parents", null, HttpStatusCode.OK))
            .EnumerateArray().Select(g => g.GetProperty("userId").GetGuid()).Order()];
        Assert.Contains(aunt, both);
        object registration = new
        {
            branchId = Riyadh,
            student = StudentFileTests.Student(await StudentFileTests.SaudiAsync(sara), "1900000027"),
            guardians = new[]
            {
                new { userId = both[1], link = new { relation = "Uncle", hasAccess = true, isPrimary = true } },
                new { userId = both[0], link = new { relation = "Aunt", hasAccess = true, isPrimary = false } },
            },
        };

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            HoldKey, [("key", AdvisoryLocks.Key("students.guardian_access", both[1]))],
            () => sara.PostAsJsonAsync(TestApi.Url(Students), registration), () => SuspendAsync(sara, student));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.OK], responses.Select(r => r.StatusCode));
    }

    /// <summary>Changing the details of a guardian writes the account, which a suspension writes too once it has the lock. Through a brother who left, so that the
    /// two commands do not wait for one student.</summary>
    [Fact]
    public async Task AGuardianChangedThroughOneChildWhileAnotherIsSuspended_DoesNotStandInTheWay()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000028");
        Guid father = await FatherOfAsync(sara, student);
        Guid brother = await ActiveAsync(sara, "1900000031");
        object link = new { relation = "Father", hasAccess = true };
        await FamilyTests.AddGuardianAsync(sara, brother, new { userId = father, link });
        await SetStatusAsync(sara, brother, "Withdrawn");
        object parent = FamilyTests.Father("2900000028", "0581000928", ContactOf("1900000028").Email);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            HoldKey, [("key", AdvisoryLocks.Key("students.guardian_access", father))],
            () => SuspendAsync(sara, student),
            () => sara.PutAsJsonAsync(TestApi.Url($"{Students}/{brother}/parents/{father}"), new { parent, link }));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.False(await Factory.ScalarAsync<bool>("select \"IsActive\" from identity.users where \"Id\" = @id", ("id", father)));
    }

    [Fact]
    public async Task AGuardianChangedAndRemovedAtOnce_AreOneAfterTheOther()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000032");
        object link = new { relation = "Aunt", hasAccess = true };
        object parent = FamilyTests.Father("1000000932", "0505550932", "aunt932@parents.test");
        Guid aunt = (await FamilyTests.AddGuardianAsync(sara, student, new { parent, link })).GetProperty("userId").GetGuid();
        Uri url = TestApi.Url($"{Students}/{student}/parents/{aunt}");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            HoldKey, [("key", AdvisoryLocks.Key("students.guardian_access", aunt))],
            () => sara.PutAsJsonAsync(url, new { parent, link }),
            () => sara.DeleteAsync(url));

        Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode, r.StatusCode.ToString()));
        Assert.Equal(0, await CountAsync("students.student_guardians where \"UserId\" = @id", aunt));
    }

    // ---------------------------------------------------------------- the student has not left

    [Fact]
    public async Task EnrollingAndMovingToAnotherBranch_LeaveTheSuspension_AndSoDoesWithdrawingTheLastEnrolment()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await ActiveAsync(ahmed, "1900000009");
        await OkAsync(SuspendAsync(ahmed, student));

        await EnrolAsync(ahmed, w, student, w.T1);
        Assert.Equal("Suspended", await StatusAsync(ahmed, student));
        JsonElement inJeddah = await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ }, HttpStatusCode.OK);
        Assert.Equal(("Enrolled", "Suspended"), (Text(inJeddah, "status"), await StatusAsync(ahmed, student)));

        // The school counts them as it did.
        JsonElement home = await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"{Students}/home", null, HttpStatusCode.OK);
        Assert.Equal(1, home.GetProperty("branches").EnumerateArray().Single(b => b.GetProperty("branchId").GetGuid() == Jeddah).GetProperty("active").GetInt32());

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/enrolments/{inJeddah.GetProperty("id").GetGuid()}/withdraw", new { }, HttpStatusCode.OK);
        Assert.Equal("Withdrawn", await StatusAsync(ahmed, student));
        Assert.Equal(JsonValueKind.Null, Assert.Single(await HistoryAsync(ahmed, student)).GetProperty("endedAt").ValueKind);

        // Moving a student who left to a branch brings them back, as enrolling does.
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer",
            new { toBranchId = Riyadh, gradeId = w.G1, groupId = w.GroupA }, HttpStatusCode.OK);
        Assert.Equal("Suspended", await StatusAsync(ahmed, student));
    }

    [Fact]
    public async Task ASuspendedStudent_KeepsAGuardian()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000010");
        Guid father = await FatherOfAsync(sara, student);
        await OkAsync(SuspendAsync(sara, student));

        await RefusedAsync(HttpStatusCode.Conflict, "students.guardians.required", sara.DeleteAsync(TestApi.Url($"{Students}/{student}/parents/{father}")));
    }

    // ---------------------------------------------------------------- the sign-in of the guardians

    [Fact]
    public async Task AGuardianWithoutAnotherChild_IsToldThatTheAccessIsPaused_AndSignsInAgainOnceItIsLifted()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000011");
        (string email, string phone) = ContactOf("1900000011");
        using HttpClient father = await FirstSignInAsync(email, phone);
        await OkAsync(SuspendAsync(sara, student));

        // Who is signed in at that moment loses the child with the next request.
        HttpStatusCode next = (await father.GetAsync(TestApi.Url($"{Students}/my-children/{student}"))).StatusCode;
        Assert.Contains(next, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound });

        foreach (HttpResponseMessage refused in new[] { await PhoneLoginAsync(phone, FatherPassword), await EmailLoginAsync(email, FatherPassword), await CodeLoginAsync(phone) })
        {
            Assert.Equal((HttpStatusCode.Unauthorized, Paused), (refused.StatusCode, await refused.CodeAsync()));
            Assert.DoesNotContain(Reason, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // Only who proves to be the guardian learns it.
        Assert.Equal("auth.invalid_credentials", await (await PhoneLoginAsync(phone, "Wrong#2026-pass")).CodeAsync());

        await OkAsync(LiftAsync(sara, student));
        using HttpClient again = await BearerAsync(await PhoneLoginAsync(phone, FatherPassword));
        Assert.Equal([student], await ChildrenAsync(again));
    }

    /// <summary>The link and the token prove who they are, as a password does.</summary>
    [Fact]
    public async Task ASetPasswordLinkAndAnOpenSession_SayThatTheAccessIsPaused_AndNothingWithoutThem()
    {
        using HttpClient sara = await SaraAsync();
        Guid invited = await ActiveAsync(sara, "1900000029");
        Guid signedIn = await ActiveAsync(sara, "1900000030");
        string token = await Factory.Emails.WaitForTokenAsync(ContactOf("1900000029").Email);
        (string email, string phone) = ContactOf("1900000030");
        using (await FirstSignInAsync(email, phone))
        {
        }

        string cookie = (await PhoneLoginAsync(phone, FatherPassword)).Headers.GetValues("Set-Cookie")
            .Single(c => c.StartsWith("masara_refresh=", StringComparison.Ordinal)).Split(';')[0];
        await OkAsync(SuspendAsync(sara, invited));
        await OkAsync(SuspendAsync(sara, signedIn));

        // Twice: the session is kept, so another tab is told the same.
        foreach (HttpResponseMessage refused in new[] { await ResetAsync(token), await RefreshAsync(cookie), await RefreshAsync(cookie) })
        {
            Assert.Equal((HttpStatusCode.Unauthorized, Paused), (refused.StatusCode, await refused.CodeAsync()));
            Assert.DoesNotContain(Reason, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal("auth.reset_token_invalid", await (await ResetAsync("made-up")).CodeAsync());
        Assert.Equal("auth.session_expired", await (await RefreshAsync("masara_refresh=made-up")).CodeAsync());

        await OkAsync(LiftAsync(sara, signedIn));
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(cookie)).StatusCode);

        // For one whose child left it is as it was.
        await OkAsync(LiftAsync(sara, invited));
        await SetStatusAsync(sara, invited, "Graduated");
        Assert.Equal("auth.reset_token_invalid", await (await ResetAsync(token)).CodeAsync());

        Task<HttpResponseMessage> ResetAsync(string with) => SendAnonymouslyAsync("reset-password", new { token = with, newPassword = FatherPassword });
        Task<HttpResponseMessage> RefreshAsync(string with) => SendAnonymouslyAsync("refresh", new { }, with);
    }

    [Fact]
    public async Task AGuardianWithAnotherChild_SignsIn_AndTheSuspendedOneIsNowhere()
    {
        using HttpClient sara = await SaraAsync();
        Guid suspended = await ActiveAsync(sara, "1900000012");
        Guid brother = await BrotherOfAsync(sara, suspended, "1900000013");
        (string email, string phone) = ContactOf("1900000012");
        using HttpClient father = await FirstSignInAsync(email, phone);

        await OkAsync(SuspendAsync(sara, suspended));

        Assert.Equal(HttpStatusCode.OK, (await PhoneLoginAsync(phone, FatherPassword)).StatusCode);
        Assert.Equal([brother], await ChildrenAsync(father));
        JsonElement his = await SchoolWorld.SendAsync(father, HttpMethod.Get, $"{Students}/my-children/{brother}", null, HttpStatusCode.OK);
        Assert.Equal(0, his.GetProperty("siblings").GetArrayLength());
        foreach (string page in new[]
        {
            $"{Students}/my-children/{suspended}", $"{Students}/my-children/{suspended}/results", $"{Students}/my-children/{suspended}/photo",
            $"/api/v1/iep/my-children/{suspended}/reports",
        })
        {
            Assert.True((await father.GetAsync(TestApi.Url(page))).StatusCode == HttpStatusCode.NotFound, page);
        }

        await OkAsync(LiftAsync(sara, suspended));
        Assert.Equal(new[] { suspended, brother }.Order(), (await ChildrenAsync(father)).Order());
    }

    [Fact]
    public async Task OnceTheOtherChildLeft_TheAccessIsPaused_AndOnceTheSuspendedOneLeftTooTheAccountIsDeactivated()
    {
        using HttpClient sara = await SaraAsync();
        Guid suspended = await ActiveAsync(sara, "1900000014");
        Guid brother = await BrotherOfAsync(sara, suspended, "1900000015");
        (string email, string phone) = ContactOf("1900000014");
        using HttpClient father = await FirstSignInAsync(email, phone);

        await OkAsync(SuspendAsync(sara, suspended));
        await SetStatusAsync(sara, brother, "Graduated");
        Assert.Equal(Paused, await (await EmailLoginAsync(email, FatherPassword)).CodeAsync());

        await SetStatusAsync(sara, suspended, "Graduated");
        Assert.Equal("auth.inactive", await (await EmailLoginAsync(email, FatherPassword)).CodeAsync());
    }

    /// <summary>Neither command may go by what the other one is about to change.</summary>
    [Fact]
    public async Task TwoChildrenOfOneGuardianSuspendedAtOnce_KeepTheGuardianOut()
    {
        using HttpClient sara = await SaraAsync();
        Guid first = await ActiveAsync(sara, "1900000016");
        Guid second = await BrotherOfAsync(sara, first, "1900000017");
        await SetStatusAsync(sara, second, "Active");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.students where \"Id\" = any(@ids) for update", [("ids", new[] { first, second })],
            () => SuspendAsync(sara, first), () => SuspendAsync(sara, second));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.False(await Factory.ScalarAsync<bool>("select \"IsActive\" from identity.users where \"Id\" = @id", ("id", await FatherOfAsync(sara, first))));
    }

    [Fact]
    public async Task AGuardianAddedMeanwhile_IsInvitedAndToldOnlyOnceItIsLifted()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000018");
        await Factory.ProcessOutboxAsync();
        await OkAsync(SuspendAsync(sara, student));
        Factory.Console.Clear();

        JsonElement added = await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000918", "0505550918", "aunt918@parents.test"), link = new { relation = "Aunt", hasAccess = true } });
        Guid aunt = added.GetProperty("userId").GetGuid();
        await Factory.ProcessOutboxAsync();
        Assert.Empty(Factory.Console.Lines);
        Assert.Equal((0, 0), (await CountAsync("identity.password_reset_tokens where \"UserId\" = @id", aunt),
            await CountAsync("notifications.notifications where \"UserId\" = @id", aunt)));

        await OkAsync(LiftAsync(sara, student));
        await Factory.ProcessOutboxAsync();
        Assert.Equal(1, await CountAsync("identity.password_reset_tokens where \"UserId\" = @id", aunt));
        Assert.Equal(1, await CountAsync(Linked, aunt));
        // Whom the student had before was told then.
        Assert.Equal(1, await CountAsync(Linked, await FatherOfAsync(sara, student)));
    }

    [Fact]
    public async Task AGuardianAddedMeanwhile_IsNotToldOfAStudentWhoLeft()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await ActiveAsync(sara, "1900000033");
        await OkAsync(SuspendAsync(sara, student));
        Guid aunt = (await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000933", "0505550933", "aunt933@parents.test"), link = new { relation = "Aunt", hasAccess = true } }))
            .GetProperty("userId").GetGuid();
        await SetStatusAsync(sara, student, "Withdrawn");

        await OkAsync(LiftAsync(sara, student));

        await Factory.ProcessOutboxAsync();
        Assert.Equal(0, await CountAsync(Linked, aunt));
    }

    private const string Linked = "notifications.notifications where \"UserId\" = @id and \"TemplateKey\" = 'students.parent_linked'";

    // ---------------------------------------------------------------- what the guardians are told

    [Fact]
    public async Task NoMessageAboutTheStudentIsSent_NotOfTheSuspensionEither_AndTheOldOnesAreHiddenUntilItIsLifted()
    {
        using HttpClient sara = await SaraAsync();
        Guid suspended = await ActiveAsync(sara, "1900000019");
        await BrotherOfAsync(sara, suspended, "1900000020");
        Guid fatherId = await FatherOfAsync(sara, suspended);
        await Factory.ProcessOutboxAsync();
        (string email, string phone) = ContactOf("1900000019");
        using HttpClient father = await FirstSignInAsync(email, phone);
        (int unread, Guid[] about) = await NotificationsAsync(father, suspended);
        Assert.NotEmpty(about);
        long stored = await CountAsync("notifications.notifications where \"UserId\" = @id", fatherId);
        Factory.Console.Clear();

        await OkAsync(SuspendAsync(sara, suspended));
        await Factory.ProcessOutboxAsync();
        await SchoolWorld.SendAsync(sara, HttpMethod.Post, $"{Students}/{suspended}/previous-schools", new { schoolName = "مدرسة تجريبية" }, HttpStatusCode.Created);
        await Factory.ProcessOutboxAsync();

        Assert.Equal(stored, await CountAsync("notifications.notifications where \"UserId\" = @id", fatherId));
        Assert.Empty(Factory.Console.Lines);
        (int whileSuspended, Guid[] shown) = await NotificationsAsync(father, suspended);
        Assert.Empty(shown);
        Assert.Equal(unread - about.Length, whileSuspended);
        Assert.Equal(HttpStatusCode.NotFound, (await father.PostAsync(TestApi.Url($"{Mine}/{about[0]}/read"), null)).StatusCode);
        await OkAsync(father.PostAsync(TestApi.Url($"{Mine}/read-all"), null), HttpStatusCode.NoContent);

        // Back as they were: what the father could not see he has not read.
        await OkAsync(LiftAsync(sara, suspended));
        await Factory.ProcessOutboxAsync();
        (int after, Guid[] again) = await NotificationsAsync(father, suspended);
        Assert.Equal(about, again);
        Assert.Equal(about.Length, after);
        Assert.Empty(Factory.Console.Lines);
    }

    [Fact]
    public async Task AFailedMessageToAGuardian_IsNotSentAgainMeanwhile()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await ActiveAsync(ahmed, "1900000021");
        await Factory.ProcessOutboxAsync();
        Guid delivery = await Factory.ScalarAsync<Guid>(
            """
            select d."Id" from notifications.deliveries d join notifications.notifications n on n."Id" = d."NotificationId"
            where n."StudentId" = @id and d."Destination" is not null limit 1
            """, ("id", student));
        await Factory.ExecuteAsync("update notifications.deliveries set \"Status\" = 3 where \"Id\" = @id", ("id", delivery));
        await OkAsync(SuspendAsync(ahmed, student));

        await RefusedAsync(HttpStatusCode.Conflict, "notifications.deliveries.student_suspended", RetryAsync());

        await OkAsync(LiftAsync(ahmed, student));
        Assert.Equal("Sent", Text(await OkAsync(RetryAsync()), "status"));

        Task<HttpResponseMessage> RetryAsync() => ahmed.PostAsync(TestApi.Url($"/api/v1/notifications/deliveries/{delivery}/retry"), null);
    }

    // ----------------------------------------------------------------

    private static Task<HttpResponseMessage> SuspendAsync(HttpClient client, Guid student, string? reason = Reason) =>
        client.PostAsJsonAsync(TestApi.Url($"{Students}/{student}/suspension"), new { reason });

    private static Task<HttpResponseMessage> LiftAsync(HttpClient client, Guid student) =>
        client.PostAsync(TestApi.Url($"{Students}/{student}/suspension/lift"), null);

    private static async Task<JsonElement[]> HistoryAsync(HttpClient client, Guid student) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Students}/{student}/suspensions", null, HttpStatusCode.OK)).EnumerateArray()];

    private static Task<HttpResponseMessage> PutStatusAsync(HttpClient client, Guid student, string status) =>
        client.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/status"), new { status });

    private static Task SetStatusAsync(HttpClient client, Guid student, string status) => OkAsync(PutStatusAsync(client, student, status));

    private static Task<JsonElement> ReadAsync(HttpClient client, Guid student) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Students}/{student}", null, HttpStatusCode.OK);

    private static async Task<string?> StatusAsync(HttpClient client, Guid student) => Text(await ReadAsync(client, student), "status");

    private static async Task<Guid> EnrolAsync(HttpClient client, SchoolWorld w, Guid student, Guid? startTermId = null) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA, startTermId }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    /// <summary>With a father of their own.</summary>
    private async Task<Guid> RegisterAsync(HttpClient client, string idNumber) =>
        (await StudentFileTests.RegisterWithGuardianAsync(client, Riyadh, await StudentFileTests.SaudiAsync(client), idNumber)).GetProperty("id").GetGuid();

    private async Task<Guid> ActiveAsync(HttpClient client, string idNumber)
    {
        Guid student = await RegisterAsync(client, idNumber);
        await SetStatusAsync(client, student, "Active");
        return student;
    }

    /// <summary>An applicant whose guardian the father of the other student is too.</summary>
    private async Task<Guid> BrotherOfAsync(HttpClient client, Guid other, string idNumber)
    {
        Guid brother = await RegisterAsync(client, idNumber);
        await FamilyTests.AddGuardianAsync(client, brother, new { userId = await FatherOfAsync(client, other), link = new { relation = "Father", hasAccess = true } });
        return brother;
    }

    private static async Task<Guid> FatherOfAsync(HttpClient client, Guid student) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Students}/{student}/parents", null, HttpStatusCode.OK))
            .EnumerateArray().First().GetProperty("userId").GetGuid();

    /// <summary>Of the father whom <see cref="StudentFileTests.GuardianFor"/> makes.</summary>
    private static (string Email, string Phone) ContactOf(string idNumber) => ($"g{idNumber}@parents.test", "058" + idNumber[^7..]);

    /// <summary>The father sets his password from the invitation and signs in with his phone.</summary>
    private async Task<HttpClient> FirstSignInAsync(string email, string phone, int invitations = 1)
    {
        string token = await Factory.Emails.WaitForTokenAsync(email, invitations);
        using HttpClient anonymous = Factory.CreateClient();
        await OkAsync(anonymous.PostAsJsonAsync(TestApi.Url($"{Auth}/reset-password"), new { token, newPassword = FatherPassword }), HttpStatusCode.NoContent);
        return await BearerAsync(await PhoneLoginAsync(phone, FatherPassword));
    }

    private async Task<HttpResponseMessage> SendAnonymouslyAsync(string action, object body, string? cookie = null)
    {
        using HttpClient client = Factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Post, TestApi.Url($"{Auth}/{action}")) { Content = JsonContent.Create(body) };
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return await client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> PhoneLoginAsync(string phone, string password)
    {
        using HttpClient client = Factory.CreateClient();
        return await client.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone"), new { phone, password });
    }

    private async Task<HttpResponseMessage> EmailLoginAsync(string email, string password)
    {
        using HttpClient client = Factory.CreateClient();
        return await client.PostAsJsonAsync(TestApi.Url(TestApi.Login), new { email, password });
    }

    private async Task<HttpResponseMessage> CodeLoginAsync(string phone)
    {
        using HttpClient client = Factory.CreateClient();
        await OkAsync(client.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/code"), new { phone }), HttpStatusCode.Accepted);
        string code = await Factory.Console.WaitForCodeAsync(phone[^2..]);
        return await client.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/verify"), new { phone, code });
    }

    private async Task<HttpClient> BearerAsync(HttpResponseMessage login)
    {
        JsonElement session = await OkAsync(Task.FromResult(login));
        HttpClient client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Text(session, "accessToken"));
        return client;
    }

    private static async Task<Guid[]> ChildrenAsync(HttpClient guardian) =>
        [.. (await SchoolWorld.SendAsync(guardian, HttpMethod.Get, $"{Students}/my-children", null, HttpStatusCode.OK))
            .EnumerateArray().Select(c => c.GetProperty("studentId").GetGuid())];

    /// <summary>The unread count, and the notifications about the student, the newest first.</summary>
    private static async Task<(int Unread, Guid[] About)> NotificationsAsync(HttpClient client, Guid student)
    {
        JsonElement mine = await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Mine}?pageSize=100", null, HttpStatusCode.OK);
        IEnumerable<JsonElement> about = mine.GetProperty("page").GetProperty("items").EnumerateArray()
            .Where(n => n.GetProperty("studentId").ValueKind == JsonValueKind.String && n.GetProperty("studentId").GetGuid() == student);
        return (mine.GetProperty("unreadCount").GetInt32(), [.. about.Select(n => n.GetProperty("id").GetGuid())]);
    }

    private Task<long> CountAsync(string from, Guid id) => Factory.ScalarAsync<long>($"select count(*) from {from}", ("id", id));

    /// <summary>Both names, as <see cref="WhoAsync"/> says them.</summary>
    private Task<string> NameAsync(string email) => Factory.ScalarAsync<string>(
        "select \"FullName\" || ' / ' || coalesce(\"FullNameEn\", '-') from identity.users where \"Email\" = @e", ("e", email));

    private static string? Text(JsonElement element, string property) => element.GetProperty(property).GetString();

    private static async Task<JsonElement> OkAsync(Task<HttpResponseMessage> request, HttpStatusCode expected = HttpStatusCode.OK)
    {
        HttpResponseMessage response = await request;
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonElement.Parse(text);
    }

    private static async Task RefusedAsync(HttpStatusCode status, string code, Task<HttpResponseMessage> request)
    {
        HttpResponseMessage response = await request;
        Assert.Equal((status, code), (response.StatusCode, await response.CodeAsync()));
    }

    /// <summary>Who set and who lifted each: a name, <c>nobody</c>, or <c>hidden</c> for somebody whom the reader may not know.</summary>
    private static async Task<(string Set, string Lifted)[]> WhoAsync(HttpClient client, Guid student)
    {
        return [.. (await HistoryAsync(client, student)).Select(s => (Who(s, "suspendedByName", "isSuspendedByHidden"), Who(s, "endedByName", "isEndedByHidden")))];

        static string Who(JsonElement suspension, string name, string flag)
        {
            string? named = suspension.GetProperty(name).GetString();
            string? inEnglish = suspension.GetProperty($"{name}En").GetString();
            // Only what is hidden is said to be, and then neither name is.
            bool isHidden = suspension.TryGetProperty(flag, out JsonElement hidden);
            Assert.True(!isHidden || hidden.GetBoolean() && named is null);
            Assert.True(named is not null || inEnglish is null);
            return isHidden ? "hidden" : named is null ? "nobody" : $"{named} / {inEnglish ?? "-"}";
        }
    }
}
