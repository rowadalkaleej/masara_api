using System.Globalization;
using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Erasure;

/// <summary>Somebody asks that a student is erased before the period ends, and the Organization Administrator decides (masara_docs, ADR 1). Ahmed is the
/// Organization Administrator, Sara the Branch Manager of Riyadh.</summary>
public sealed class ErasureRequestTests(ApiFactory factory) : ErasureRequestTestBase(factory)
{
    private static readonly string[] RecordsOnly = ["students.erasure.request"];

    // ---- recording

    [Fact]
    public async Task TheSchoolRecordsWhoAsksForWhomAndWhen_AndOneRequestAtATime()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1700000001");
        Guid father = await Factory.ScalarAsync<Guid>("select \"UserId\" from students.student_guardians where \"StudentId\" = @id", ("id", student));

        JsonElement request = await OkAsync(
            PostAsync(sara, $"{Students}/{student}/erasure-requests", new { askedBy = "Guardian", guardianUserId = father, contact = Contact }), HttpStatusCode.Created);

        Assert.Equal((student, "Guardian", "Father", "+966591234577"), (request.GetProperty("studentId").GetGuid(), request.GetProperty("askedBy").GetString(),
            request.GetProperty("relation").GetString(), request.GetProperty("contact").GetString()));
        Assert.Contains("خالد", request.GetProperty("name").GetString(), StringComparison.Ordinal);
        Assert.Equal(30, request.GetProperty("daysLeft").GetInt32());
        Assert.Equal(Text(Today.AddDays(30)), request.GetProperty("dueOn").GetString());
        Assert.NotNull(request.GetProperty("recordedByName").GetString());

        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.open", PostAsync(sara, $"{Students}/{student}/erasure-requests", FormerGuardian()));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.guardians.not_found",
            PostAsync(sara, $"{Students}/{await RegisterAsync(sara, "1700000002")}/erasure-requests", new { askedBy = "Guardian", guardianUserId = father }));
    }

    [Fact]
    public async Task TwoRequestsAtTheSameMoment_LeaveOne()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1700000003");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.students where \"Id\" = @id for update", [("id", student)],
            () => PostAsync(sara, $"{Students}/{student}/erasure-requests", FormerGuardian()),
            () => PostAsync(sara, $"{Students}/{student}/erasure-requests", FormerGuardian()));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode));
        Assert.Equal(1, await CountAsync("students.erasure_requests where \"StudentId\" = @id", ("id", student)));
    }

    [Fact]
    public async Task TheStudentAsksWhenOldEnough_AndFrom18AGuardianNeedsAProof()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1700000004");
        string url = $"{Students}/{student}/erasure-requests";
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.student_too_young", PostAsync(sara, url, new { askedBy = "Student" }));

        await BornAsync(student, Today.AddYears(-18));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "students.erasure_requests.proof_required", PostAsync(sara, url, FormerGuardian()));
        JsonElement proved = await OkAsync(PostAsync(sara, url, FormerGuardian(proof: "صك ولاية")), HttpStatusCode.Created);
        Assert.Equal("صك ولاية", proved.GetProperty("guardianshipProof").GetString());

        Guid other = await RegisterAsync(sara, "1700000005");
        await BornAsync(other, Today.AddYears(-18));
        JsonElement own = await OkAsync(PostAsync(sara, $"{Students}/{other}/erasure-requests", new { askedBy = "Student" }), HttpStatusCode.Created);
        Assert.Equal(JsonValueKind.Null, own.GetProperty("name").ValueKind);
    }

    /// <summary>The grade of the last enrolment counts, and not the age.</summary>
    [Fact]
    public async Task AStudentOfGrade10_AsksWhateverTheirAge()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1700000006");
        await BornAsync(student, Today.AddYears(-17));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.student_too_young",
            PostAsync(ahmed, $"{Students}/{student}/erasure-requests", new { askedBy = "Student" }));

        await Factory.ExecuteAsync("update education.grades set \"Code\" = 'G10' where \"Id\" = @id", ("id", w.G1));
        await BornAsync(student, Today.AddYears(-14));
        await RecordAsync(ahmed, student, new { askedBy = "Student" });
    }

    [Fact]
    public async Task InAnotherBranch_NothingIsFound_AndNeitherRecordedNorRead()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1700000007");
        Guid request = await RecordAsync(ahmed, student);
        using HttpClient staff = await StaffAsync(ahmed, "salem", "administrative_staff", Jeddah);

        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.students.not_found", PostAsync(staff, $"{Students}/{student}/erasure-requests", FormerGuardian()));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.erasure_requests.not_found", staff.GetAsync(TestApi.Url($"{Requests}/{request}")));
        Assert.Equal(0, (await GetAsync(staff, Requests)).GetProperty("totalCount").GetInt32());

        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(mohamed, $"{Students}/{student}/erasure-requests", FormerGuardian())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mohamed.GetAsync(TestApi.Url(Requests))).StatusCode);
    }

    // ---- refusing and extending

    [Fact]
    public async Task ARefusal_NeedsAReasonOfTheList_AndTheNoteIsForWhoDecides()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid request = await RecordAsync(sara, await RegisterAsync(sara, "1700000008"));

        Assert.Equal(HttpStatusCode.Forbidden, (await RefuseAsync(sara, request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefuseAsync(ahmed, request, reason: "Because")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefuseAsync(ahmed, request, reason: null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefuseAsync(ahmed, request, tell: null)).StatusCode);

        JsonElement decision = (await OkAsync(RefuseAsync(ahmed, request, reason: "RepeatedWithoutCause", note: "للإدارة فقط"))).GetProperty("decision");
        Assert.Equal(("Refused", "RepeatedWithoutCause", "للإدارة فقط", "No"), (decision.GetProperty("decision").GetString(), decision.GetProperty("refusalReason").GetString(),
            decision.GetProperty("note").GetString(), decision.GetProperty("telling").GetString()));
        Assert.NotNull(decision.GetProperty("byName").GetString());

        JsonElement read = await GetAsync(sara, $"{Requests}/{request}");
        Assert.Equal("RepeatedWithoutCause", read.GetProperty("decision").GetProperty("refusalReason").GetString());
        Assert.Equal(JsonValueKind.Null, read.GetProperty("decision").GetProperty("note").ValueKind);
        Assert.Equal(JsonValueKind.Null, read.GetProperty("daysLeft").ValueKind);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.decided", ApproveAsync(ahmed, request));
        Assert.Equal(0, (await GetAsync(sara, $"{Requests}?open=true")).GetProperty("totalCount").GetInt32());
        Assert.Equal(1, (await GetAsync(sara, $"{Requests}?open=false")).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task TheTimeIsExtendedOnce_ByUpTo30Days_BeforeItEnds()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid request = await RecordAsync(sara, await RegisterAsync(sara, "1700000009"));
        static Task<HttpResponseMessage> Extend(HttpClient client, Guid id, int days, string? reason = "ننتظر رد فرع آخر") =>
            PostAsync(client, $"{Requests}/{id}/extend", new { days, reason, tell = false });

        Assert.Equal(HttpStatusCode.Forbidden, (await Extend(sara, request, 10)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Extend(ahmed, request, 31)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Extend(ahmed, request, 10, null)).StatusCode);
        Assert.Equal(60, (await OkAsync(Extend(ahmed, request, 30))).GetProperty("daysLeft").GetInt32());
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.already_extended", Extend(ahmed, request, 1));

        Guid late = await RecordAsync(sara, await RegisterAsync(sara, "1700000010"));
        await Factory.ExecuteAsync("update students.erasure_requests set \"DueOn\" = @today where \"Id\" = @id", ("today", Today), ("id", late));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.extension_too_late", Extend(ahmed, late, 10));
        await Factory.ExecuteAsync("update students.erasure_requests set \"DueOn\" = @day where \"Id\" = @id", ("day", Today.AddDays(-4)), ("id", late));
        Assert.Equal(-4, (await GetAsync(sara, $"{Requests}/{late}")).GetProperty("daysLeft").GetInt32());
    }

    // ---- who is named

    /// <summary>The same rule as in the history of the student.</summary>
    [Fact]
    public async Task WhoOnlyRecords_IsToldOfTheColleagues_AndThatTheAdministratorIsHidden_WhoDecidesOfEverybody()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient salem = await StaffAsync(ahmed, "salem", "administrative_staff", Riyadh);
        await Factory.SetNameEnAsync(ApiFactory.Ahmed, "Ahmed in English");
        await Factory.SetNameEnAsync(ApiFactory.Sara, "Sara in English");
        (string byAhmed, string bySara) = (await NameAsync(ApiFactory.Ahmed), await NameAsync(ApiFactory.Sara));
        Guid request = await RecordAsync(sara, await RegisterAsync(sara, "1700000040"));
        Assert.Equal((bySara, "nobody", "nobody"), await WhoAsync(salem, request));
        await OkAsync(ExtendAsync(ahmed, request));
        await OkAsync(RefuseAsync(ahmed, request));

        foreach (HttpClient colleague in new[] { sara, salem })
        {
            Assert.Equal((bySara, "hidden", "hidden"), await WhoAsync(colleague, request));
        }

        Assert.Equal((bySara, byAhmed, byAhmed), await WhoAsync(ahmed, request));
    }

    [Fact]
    public async Task AfterATransfer_TheNewBranchIsNotToldOfWhoWorksInTheOldOne_AlsoWhenBothAreOnOnePage()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        using HttpClient huda = await StaffAsync(ahmed, "huda", "administrative_staff", Riyadh);
        using HttpClient salem = await StaffAsync(ahmed, "salem", "administrative_staff", Jeddah);
        using HttpClient both = await RecorderOfBothBranchesAsync(ahmed);
        Guid moves = await RegisterAsync(huda, "1700000041");
        (Guid stays, Guid moved) = (await RecordAsync(huda, await RegisterAsync(huda, "1700000042")), await RecordAsync(huda, moves));
        Assert.Equal(("huda / -", "nobody", "nobody"), await WhoAsync(both, moved));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{moves}/transfer", new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ }, HttpStatusCode.OK);

        Assert.Equal(("hidden", "nobody", "nobody"), await WhoAsync(salem, moved));
        Assert.Equal(("huda / -", "nobody", "nobody"), await WhoAsync(both, stays));
        Assert.Equal(("hidden", "nobody", "nobody"), await WhoAsync(both, moved));
        Assert.Equal(("huda / -", "nobody", "nobody"), await WhoAsync(ahmed, moved));
    }

    [Fact]
    public async Task WhoMayBeNamed_IsAskedOnceForEachBranch_HoweverManyRequestsArePutOnThePage()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient salem = await StaffAsync(ahmed, "salem", "administrative_staff", Jeddah);
        using HttpClient both = await RecorderOfBothBranchesAsync(ahmed);
        await RecordAsync(sara, await RegisterAsync(sara, "1700000043"));
        await RecordAsync(ahmed, await RegisterAsync(sara, "1700000044"));
        await GetAsync(both, Requests);
        using QueryCounter identity = new("IdentityModuleDbContext");
        int ofOneBranch = await QueriesAsync(2);

        await RecordAsync(salem, await RegisterAsync(salem, "1700000045", branch: Jeddah));
        int ofTwoBranches = await QueriesAsync(3);
        await RecordAsync(ahmed, await RegisterAsync(salem, "1700000046", branch: Jeddah));
        await RecordAsync(ahmed, await RegisterAsync(sara, "1700000047"));

        Assert.Equal(ofTwoBranches, await QueriesAsync(5));
        Assert.True(ofTwoBranches > ofOneBranch, "The second branch is asked about too.");

        async Task<int> QueriesAsync(int requests)
        {
            identity.Reset();
            Assert.Equal(requests, (await GetAsync(both, Requests)).GetProperty("totalCount").GetInt32());
            return identity.Count;
        }
    }

    // ---- approving: this is the first way to an erasure

    [Fact]
    public async Task ARequestForAnActiveStudent_IsNotApproved()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1700000011");
        await SetStatusAsync(ahmed, student, "Active");
        Guid request = await RecordAsync(ahmed, student);

        Assert.True((await GetAsync(ahmed, $"{Requests}/{request}/preview")).GetProperty("isActive").GetBoolean());
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.student_active", ApproveAsync(ahmed, request));

        await AssertUntouchedAsync(student);
        Assert.Equal(JsonValueKind.Null, (await GetAsync(ahmed, $"{Requests}/{request}")).GetProperty("decision").ValueKind);
    }

    [Fact]
    public async Task OnlyTheOrganizationAdministratorApproves()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient platform = await AdminAsync();
        Guid student = await RegisterAsync(sara, "1700000012");
        Guid request = await RecordAsync(sara, student);
        await SetStatusAsync(sara, student, "Withdrawn");

        foreach (HttpClient other in new[] { sara, platform })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(other, request)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(TestApi.Url($"{Requests}/{request}/preview"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PlaceHoldAsync(other, student)).StatusCode);
        }

        await AssertUntouchedAsync(student);

        // The choice whether to tell the person is never assumed.
        Assert.Equal(HttpStatusCode.BadRequest, (await ApproveAsync(ahmed, request, tell: null)).StatusCode);
        await AssertUntouchedAsync(student);
    }

    [Fact]
    public async Task AnApprovalBeforeThe10Years_ErasesTheRest_AndLeavesTheMedicalRecords()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1700000013");
        // An older request, a lifted hold and the open request all have words in them.
        Assert.Equal(HttpStatusCode.OK, (await RefuseAsync(ahmed, await RecordAsync(ahmed, student), note: "ملاحظة قديمة")).StatusCode);
        await OkAsync(PlaceHoldAsync(ahmed, student, note: "رقم القضية"), HttpStatusCode.Created);
        await OkAsync(LiftHoldAsync(ahmed, student), HttpStatusCode.NoContent);
        Guid request = await RecordAsync(ahmed, student);

        JsonElement preview = await GetAsync(ahmed, $"{Requests}/{request}/preview");
        Assert.Equal(Rest, Strings(preview.GetProperty("goes")));
        Assert.Equal(Medical, Strings(preview.GetProperty("stays")));
        Assert.Equal((Text(Today.AddYears(10)), "LawSetsPeriod", Text(Today.AddDays(90))), (preview.GetProperty("medicalKeptUntil").GetString(),
            preview.GetProperty("medicalKeptBecause").GetString(), preview.GetProperty("backupExpiresOn").GetString()));

        await Factory.ExecuteAsync("""
            update identity.users set "FullNameEn" = 'Father in English' where "Id" = (select "UserId" from students.student_guardians where "StudentId" = @id)
            """, ("id", student));
        JsonElement approved = await OkAsync(ApproveAsync(ahmed, request, note: "ملاحظة القرار"));

        JsonElement erased = approved.GetProperty("erased");
        Assert.Equal(Rest, Strings(erased.GetProperty("parts")));
        Assert.Equal((Text(Today.AddYears(10)), Text(Today.AddDays(90))), (erased.GetProperty("medicalKeptUntil").GetString(), erased.GetProperty("backupExpiresOn").GetString()));
        Assert.Equal("Guardian", Assert.Single(erased.GetProperty("recipients").EnumerateArray()).GetProperty("kind").GetString());
        Assert.Equal("Father in English", erased.GetProperty("recipients")[0].GetProperty("nameEn").GetString());
        Assert.Equal(1, await CountAsync("students.erasures where \"StudentId\" = @id and \"Rest\" and not \"Medical\" and \"Reason\" = 'Request'", ("id", student)));
        Assert.Equal(1, await CountAsync("students.students where \"Id\" = @id", ("id", student)));

        // What stays of both requests: who by kind, when, the decision and its reason. No words and no names.
        JsonElement kept = await GetAsync(ahmed, $"{Requests}/{request}");
        Assert.Equal(("FormerGuardian", "Approved"), (kept.GetProperty("askedBy").GetString(), kept.GetProperty("decision").GetProperty("decision").GetString()));
        Assert.Equal(2, await CountAsync("""
            students.erasure_requests where "StudentId" = @id and "Decision" is not null and "DecidedBy" is not null and "Name" is null and "Relation" is null and "Contact" is null
                and "GuardianshipProof" is null and "ExtensionReason" is null and "DecisionNote" is null
            """, ("id", student)));
        Assert.Equal(1, await CountAsync("students.erasure_holds where \"StudentId\" = @id and \"Note\" is null", ("id", student)));
    }

    [Fact]
    public async Task AnApprovalAfterThe10Years_ErasesTheMedicalRecordsToo()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1700000014");
        await SetStatusAsync(ahmed, student, "Graduated");
        await LeftAgoAsync(student, "10 years 2 days");
        Guid request = await RecordAsync(ahmed, student);

        JsonElement approved = await OkAsync(ApproveAsync(ahmed, request, parts: Both));

        Assert.Equal(Both, Strings(approved.GetProperty("erased").GetProperty("parts")));
        Assert.Equal(JsonValueKind.Null, approved.GetProperty("erased").GetProperty("medicalKeptUntil").ValueKind);
        Assert.Equal(JsonValueKind.Null, approved.GetProperty("request").GetProperty("studentNameAr").ValueKind);
        Assert.Equal(0, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
        string byAhmed = await NameAsync(ApiFactory.Ahmed);
        Assert.Equal((byAhmed, "nobody", byAhmed), await WhoAsync(ahmed, request));
    }

    /// <summary>The page said that the medical records stay. They can be due by the time somebody confirms it.</summary>
    [Fact]
    public async Task OtherPartsThanWereConfirmed_EraseNothing()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1700000021");
        await SetStatusAsync(ahmed, student, "Withdrawn");
        await LeftAgoAsync(student, "10 years -2 days");
        Guid request = await RecordAsync(ahmed, student);
        string[] confirmed = Strings((await GetAsync(ahmed, $"{Requests}/{request}/preview")).GetProperty("goes"));
        Assert.Equal(Rest, confirmed);

        await LeftAgoAsync(student, "10 years 2 days");
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.parts_changed", ApproveAsync(ahmed, request, parts: confirmed));
        Assert.Equal(HttpStatusCode.BadRequest, (await ApproveAsync(ahmed, request, parts: [])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ApproveAsync(ahmed, request, parts: ["Everything"])).StatusCode);

        await AssertUntouchedAsync(student);
        Assert.Equal(JsonValueKind.Null, (await GetAsync(ahmed, $"{Requests}/{request}")).GetProperty("decision").ValueKind);
    }

    // ---- two at the same moment

    [Theory]
    [InlineData("approve", "approve", 1)]
    [InlineData("approve", "refuse", 1)]
    [InlineData("refuse", "approve", 0)]
    public async Task OfTwoDecisionsAtOnce_TheFirstCounts(string first, string second, int erasures)
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1700000022");
        await SetStatusAsync(ahmed, student, "Withdrawn");
        Guid request = await RecordAsync(ahmed, student);
        Task<HttpResponseMessage> Decide(string how) => how == "approve" ? ApproveAsync(ahmed, request) : RefuseAsync(ahmed, request);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.students where \"Id\" = @id for update", [("id", student)], () => Decide(first), () => Decide(second));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.decided", Task.FromResult(responses[1]));
        Assert.Equal(erasures, await CountAsync("students.erasures where \"StudentId\" = @id", ("id", student)));
        Assert.Equal(first == "approve" ? "Approved" : "Refused",
            (await GetAsync(ahmed, $"{Requests}/{request}")).GetProperty("decision").GetProperty("decision").GetString());
    }

    // ---- telling the person

    [Fact]
    public async Task TellingThePerson_SendsToTheContact_WhichThenIsNowhere()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1700000015");
        await SetStatusAsync(ahmed, student, "Withdrawn");
        Guid request = await RecordAsync(ahmed, student);
        await Factory.ProcessOutboxAsync();
        Factory.Console.Clear();

        JsonElement approved = await OkAsync(ApproveAsync(ahmed, request, tell: true));
        Assert.Equal("Waiting", approved.GetProperty("request").GetProperty("decision").GetProperty("telling").GetString());
        Assert.Equal(1, await CountAsync("students.erasure_messages where \"BackupExpiresOn\" = @day", ("day", Today.AddDays(90))));
        // The event is kept, so not even it may hold the contact or the student.
        Assert.Equal(0, await CountAsync("shared.outbox_messages where content::text like '%591234577%' or content::text like @id", ("id", $"%{student}%")));
        await DeliverAsync();

        // What it says is in ErasureMessageTests. The log does not hold it.
        string line = Assert.Single(Factory.Console.Lines);
        Assert.StartsWith("[notifications:console] Sms to +9665", line, StringComparison.Ordinal);
        Assert.EndsWith("(private: the text is not written)", line, StringComparison.Ordinal);
        Assert.Equal("Sent", (await GetAsync(ahmed, $"{Requests}/{request}")).GetProperty("decision").GetProperty("telling").GetString());
        await AssertContactIsNowhereAsync("591234577");
    }

    [Fact]
    public async Task WithoutTelling_NothingIsSent_AndTheContactGoesWithTheDecision()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid request = await RecordAsync(ahmed, await RegisterAsync(ahmed, "1700000016"));
        await Factory.ProcessOutboxAsync();
        Factory.Console.Clear();

        await OkAsync(RefuseAsync(ahmed, request, tell: false));
        await DeliverAsync();

        Assert.Empty(Factory.Console.Lines);
        await AssertContactIsNowhereAsync("591234577");
    }

    [Fact]
    public async Task AnExtensionAndARefusal_AreTold_ToAnEmailToo_AndTheReasonIsInNoLog()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid request = await RecordAsync(ahmed, await RegisterAsync(ahmed, "1700000017"), FormerGuardian("asker@parents.test"));
        await Factory.ProcessOutboxAsync();
        Factory.Console.Clear();

        await OkAsync(PostAsync(ahmed, $"{Requests}/{request}/extend", new { days = 10, reason = "ننتظر رد فرع آخر", tell = true }));
        await DeliverAsync();
        string extended = Assert.Single(Factory.Console.Lines);
        Assert.StartsWith("[notifications:console] Email to", extended, StringComparison.Ordinal);
        Assert.DoesNotContain("ننتظر", extended, StringComparison.Ordinal);
        Assert.Equal("Sent", (await GetAsync(ahmed, $"{Requests}/{request}")).GetProperty("extension").GetProperty("telling").GetString());

        // The contact stays for the answer that is still to come.
        await OkAsync(RefuseAsync(ahmed, request, tell: true, note: "للإدارة فقط"));
        await DeliverAsync();
        Assert.Equal(2, Factory.Console.Lines.Count);
        await AssertContactIsNowhereAsync("asker@parents.test");
    }

    [Fact]
    public async Task AMessageThatFinallyFails_SaysSo_AndTheContactGoesToo()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid request = await RecordAsync(ahmed, await RegisterAsync(ahmed, "1700000018"));
        await Factory.ExecuteAsync("delete from notifications.templates where \"Key\" = 'students.erasure_refused'");

        await OkAsync(RefuseAsync(ahmed, request, tell: true));
        await DeliverAsync();

        Assert.Equal("Failed", (await GetAsync(ahmed, $"{Requests}/{request}")).GetProperty("decision").GetProperty("telling").GetString());
        await AssertContactIsNowhereAsync("591234577");
    }

    /// <summary>Whatever went wrong: the event was never handled, or its answer never came.</summary>
    [Fact]
    public async Task AMessageThatIsUnfinishedAfterADay_IsEndedByAJob_AndTheContactGoes()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid request = await RecordAsync(ahmed, await RegisterAsync(ahmed, "1700000020"));
        await OkAsync(RefuseAsync(ahmed, request, tell: true));
        await Factory.ExecuteAsync("delete from shared.outbox_messages");

        await RunJobAsync("students.unfinished-erasure-messages");
        Assert.Equal(1, await CountAsync("students.erasure_messages"));

        await Factory.ExecuteAsync("update students.erasure_messages set \"CreatedAt\" = now() - interval '25 hours'");
        await RunJobAsync("students.unfinished-erasure-messages");
        Assert.Equal("Failed", (await GetAsync(ahmed, $"{Requests}/{request}")).GetProperty("decision").GetProperty("telling").GetString());
        await AssertContactIsNowhereAsync("591234577");
    }

    [Fact]
    public async Task WithoutAContact_NobodyCanBeTold()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid request = await RecordAsync(ahmed, await RegisterAsync(ahmed, "1700000019"), FormerGuardian(contact: null));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.no_contact", RefuseAsync(ahmed, request, tell: true));
        await OkAsync(RefuseAsync(ahmed, request, tell: false));
    }

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private Task BornAsync(Guid student, DateOnly day) =>
        Factory.ExecuteAsync("update students.students set \"DateOfBirth\" = @day where \"Id\" = @id", ("day", day), ("id", student));

    private async Task AssertContactIsNowhereAsync(string contact)
    {
        (string Name, object Value) like = ("like", $"%{contact}%");
        Assert.Equal(0, await CountAsync("students.erasure_messages"));
        Assert.Equal(0, await CountAsync("students.erasure_requests r where r::text like @like", like));
        Assert.Equal(0, await CountAsync("notifications.notifications n where n::text like @like", like));
        Assert.Equal(0, await CountAsync("notifications.deliveries d where d::text like @like", like));
        Assert.Equal(0, await CountAsync("shared.outbox_messages o where o::text like @like", like));
        Assert.Equal(0, await CountAsync("shared.audit_logs a where a::text like @like", like));
    }

    /// <summary>Records in both branches and may list users in neither.</summary>
    private async Task<HttpClient> RecorderOfBothBranchesAsync(HttpClient ahmed)
    {
        Guid records = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = "مسجل", nameEn = "Recorder", level = "branch", permissions = RecordsOnly }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await CreateUserAsync(ahmed, "both", (records, Riyadh), (records, Jeddah));
        return await SignInNewUserAsync("both", Riyadh);
    }

    private static Task<HttpResponseMessage> ExtendAsync(HttpClient client, Guid request) =>
        PostAsync(client, $"{Requests}/{request}/extend", new { days = 5, reason = "ننتظر رد فرع آخر", tell = false });

    /// <summary>Both names, as <see cref="WhoAsync"/> says them.</summary>
    private Task<string> NameAsync(string email) => Factory.ScalarAsync<string>(
        "select \"FullName\" || ' / ' || coalesce(\"FullNameEn\", '-') from identity.users where \"Email\" = @e", ("e", email));

    /// <summary>Who recorded, extended and decided it: a name, <c>nobody</c>, or <c>hidden</c> for somebody whom the reader may not know. The list and the
    /// request itself say the same.</summary>
    private static async Task<(string Recorded, string Extended, string Decided)> WhoAsync(HttpClient client, Guid request)
    {
        JsonElement read = await GetAsync(client, $"{Requests}/{request}");
        JsonElement listed = (await GetAsync(client, Requests)).GetProperty("items").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == request);
        (string, string, string) who = Of(read);
        Assert.Equal(who, Of(listed));
        return who;

        static (string, string, string) Of(JsonElement r) =>
            (Who(r, "recordedByName", "isRecordedByHidden"), Who(r.GetProperty("extension"), "byName", "isByHidden"), Who(r.GetProperty("decision"), "byName", "isByHidden"));

        static string Who(JsonElement of, string name, string flag)
        {
            if (of.ValueKind == JsonValueKind.Null)
            {
                return "nobody";
            }

            string? named = of.GetProperty(name).GetString();
            string? inEnglish = of.GetProperty($"{name}En").GetString();
            // Only what is hidden is said to be, and then neither name is.
            bool isHidden = of.TryGetProperty(flag, out JsonElement hidden);
            Assert.True(!isHidden || hidden.GetBoolean() && named is null);
            Assert.True(named is not null || inEnglish is null);
            return isHidden ? "hidden" : named is null ? "nobody" : $"{named} / {inEnglish ?? "-"}";
        }
    }
}
