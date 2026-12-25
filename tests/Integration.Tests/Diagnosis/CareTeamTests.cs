using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 71: a Supervisor sets a student's care team, and being on it is what gives access to the
/// student's diagnosis. Mohamed is a specialist in Riyadh and Dammam, Sara the Branch Manager of Riyadh.</summary>
public sealed class CareTeamTests(ApiFactory factory) : DiagnosisTestBase(factory)
{
    private const string Teacher = "teacher";
    private const string Specialist = "specialist";
    private const string NoStudent = "diagnosis.students.not_found";
    private static readonly byte[] Pdf = "%PDF-1.7 consent"u8.ToArray();
    private static readonly string[] SpecialistMark = ["iep.specialists.assignable"];

    [Fact]
    public async Task ASupervisor_AddsAStaffMemberOfTheBranch_AndRemovesThem_AndAccessFollowsAtOnce()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient mohamed = await MohamedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, mohamed.GetAsync(TestApi.Url(RecordsOf(w.Student))));

        JsonElement added = await AddMemberAsync(w.Huda, w.Student, mohamedId);

        JsonElement member = Assert.Single(Members(added));
        Assert.Equal(mohamedId, Id(member.GetProperty("user")));
        Assert.Equal("huda", Text(member.GetProperty("addedBy"), "fullName"));
        Assert.InRange(member.GetProperty("addedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.Equal(w.Student, Id((await GetAsync(mohamed, RecordsOf(w.Student))).GetProperty("student")));
        Assert.Equal(mohamedId, Id(Assert.Single(Members(await GetAsync(mohamed, TeamOf(w.Student)))).GetProperty("user")));

        JsonElement removed = await SendAsync(w.Huda, HttpMethod.Post, $"{TeamOf(w.Student)}/{mohamedId}/remove", null, HttpStatusCode.OK);

        Assert.Empty(Members(removed));
        foreach (string url in new[] { RecordsOf(w.Student), TeamOf(w.Student) })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, mohamed.GetAsync(TestApi.Url(url)));
        }
    }

    [Fact]
    public async Task OnlyAnActiveTeacherOrSpecialistOfTheStudentsBranch_IsAdded_AndOnce()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid inJeddah = await CreateUserAsync(w.Ahmed, "jeddahs", Teacher, Jeddah);
        Guid gone = await CreateUserAsync(w.Ahmed, "gone", Teacher, Riyadh);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/identity/users/{gone}/deactivate", null, HttpStatusCode.NoContent);

        // A custom role that is only called like the system one, with what marks a specialist.
        Guid custom = Id(await SendAsync(w.Ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = "أخصائي فرعي", nameEn = "Specialist of the branch", level = "branch", permissions = SpecialistMark },
            HttpStatusCode.Created));
        Guid called = await CreateUserAsync(w.Ahmed, "called", "administrative_staff", Riyadh);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, called, custom, Riyadh)).StatusCode);

        foreach (Guid other in new[]
        {
            inJeddah, gone, called, Guid.CreateVersion7(), await Factory.UserIdAsync(ApiFactory.Sara), await Factory.UserIdAsync("huda@masara.test"),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.care_team.not_staff_of_branch", TryAddAsync(w.Huda, w.Student, other));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "validation.failed", TryAddAsync(w.Huda, w.Student, null));

        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        await AddMemberAsync(w.Huda, w.Student, mohamed);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "diagnosis.care_team.already_member", TryAddAsync(w.Layla, w.Student, mohamed));
        Assert.Single(Members(await GetAsync(w.Huda, TeamOf(w.Student))));
    }

    [Fact]
    public async Task TwoSupervisors_AddingTheSamePersonAtOnce_PutThemOnTheCareTeamOnce()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            """
            insert into diagnosis.student_care_team_members ("Id", "StudentId", "UserId", "AddedBy", "AddedAt")
            select gen_random_uuid(), @student, @member, "Id", now() from identity.users where "Email" = 'layla@masara.test'
            """,
            [("student", w.Student), ("member", mohamed)], () => TryAddAsync(w.Huda, w.Student, mohamed));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "diagnosis.care_team.already_member", Task.FromResult(late));
        Assert.Equal("layla", Text(Assert.Single(Members(await GetAsync(w.Huda, TeamOf(w.Student)))).GetProperty("addedBy"), "fullName"));
    }

    [Fact]
    public async Task RequiredSpecializations_AreThoseOfTheCurrentDiagnosesAndTheirCategories_AndShowWhetherAMemberCoversThem()
    {
        using DiagnosisWorld w = await WorldAsync();
        Specializations s = await RequireSpecializationsAsync(w);
        Guid autism = await StaffWithAsync(w, "autism", [Teacher], s.Autism);
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);

        // Nothing is required yet, so nobody is outside.
        JsonElement page = await AddMemberAsync(w.Huda, w.Student, mohamed);
        Assert.Empty(Required(page));
        Assert.False(Assert.Single(Members(page)).GetProperty("isOutsideSpecialization").GetBoolean());

        JsonElement autismRecord = await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.Autism);
        await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.HearingLoss);
        page = await GetAsync(w.Huda, TeamOf(w.Student));
        Assert.Equal([("AUTISM", false), ("BEHAVIOUR", false), ("HEARING-T", false)], Required(page));
        Assert.True(Assert.Single(Members(page)).GetProperty("isOutsideSpecialization").GetBoolean());

        // An uncovered one stops nothing: the Supervisor still adds someone who matches, and someone who does not.
        page = await AddMemberAsync(w.Huda, w.Student, autism);
        Assert.Equal([("AUTISM", true), ("BEHAVIOUR", false), ("HEARING-T", false)], Required(page));
        Assert.Equal([(mohamed, true, ""), (autism, false, "AUTISM")], Members(page).Select(Mark));

        // Only the Current diagnoses count.
        await SendVersionedAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/medical-diagnoses/{Id(autismRecord)}/no-longer-applies", null, null);
        page = await GetAsync(w.Huda, TeamOf(w.Student));
        Assert.Equal([("HEARING-T", false)], Required(page));
        Assert.All(Members(page), m => Assert.True(m.GetProperty("isOutsideSpecialization").GetBoolean()));
    }

    [Fact]
    public async Task TheCandidates_AreTheBranchsTeachersAndSpecialistsNotOnTheTeam_TheMatchingFirst()
    {
        using DiagnosisWorld w = await WorldAsync();
        Specializations s = await RequireSpecializationsAsync(w);
        await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.Autism);
        await StaffWithAsync(w, "zaid", [Teacher, Specialist], s.Behaviour);
        await StaffWithAsync(w, "basma", [Teacher], s.Hearing);
        await StaffWithAsync(w, "yara", [Teacher], s.Autism, s.Hearing);
        Guid member = await StaffWithAsync(w, "amal", [Teacher], s.Autism);
        await CreateUserAsync(w.Ahmed, "jeddahs", Teacher, Jeddah);
        await AddMemberAsync(w.Huda, w.Student, member);

        JsonElement[] all = await CandidatesAsync(w.Huda, w.Student);

        Assert.Equal(["yara", "zaid", "Mohamed Al-Otaibi", "basma"], all.Select(c => Text(c.GetProperty("user"), "fullName")));
        Assert.Equal([true, true, false, false], all.Select(c => c.GetProperty("matches").GetBoolean()));
        Assert.Equal(["AUTISM", "HEARING-T"], all[0].GetProperty("specializations").EnumerateArray().Select(x => Text(x, "code")));
        Assert.Equal("zaid", Text(Assert.Single(await CandidatesAsync(w.Huda, w.Student, "ZAI")).GetProperty("user"), "fullName"));
        Assert.Empty(await CandidatesAsync(w.Huda, w.Student, "amal"));
    }

    [Fact]
    public async Task ABranchManager_AddsMatchingStaffOnly_AndRemovesNobody()
    {
        using DiagnosisWorld w = await WorldAsync();
        Specializations s = await RequireSpecializationsAsync(w);
        Guid matching = await StaffWithAsync(w, "matching", [Teacher], s.Autism);
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        using HttpClient sara = await SaraAsync();
        const string outside = "diagnosis.care_team.outside_specialization";

        // With nothing required nobody matches.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, outside, TryAddAsync(sara, w.Student, matching));
        await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.Autism);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, outside, TryAddAsync(sara, w.Student, mohamed));
        Assert.Equal([true, false], (await CandidatesAsync(sara, w.Student)).Select(c => c.GetProperty("matches").GetBoolean()));
        JsonElement page = await AddMemberAsync(sara, w.Student, matching);

        Assert.Equal((false, true, false), May(page));
        Assert.Equal("Sara Al-Qahtani", Text(Assert.Single(Members(page)).GetProperty("addedBy"), "fullName"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.care_team.not_allowed", RemoveAsync(sara, w.Student, matching));

        Guid inJeddah = await RegisterAsync(w.Ahmed, Jeddah, "1800000002");
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, TryAddAsync(sara, inJeddah, matching));
    }

    [Fact]
    public async Task ASpecialistWhoIsNoTeacher_GivenARequiredSpecialization_CoversIt_AndIsAddedByABranchManager()
    {
        using DiagnosisWorld w = await WorldAsync();
        Specializations s = await RequireSpecializationsAsync(w);
        await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.Autism);
        await CreateUserAsync(w.Ahmed, "basma", Teacher, Riyadh);
        Guid yara = await CreateUserAsync(w.Ahmed, "yara", Specialist, Riyadh);
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient sara = await SaraAsync();
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.care_team.outside_specialization", TryAddAsync(sara, w.Student, yara));

        await SendAsync(nora, HttpMethod.Put, $"/api/v1/education/branches/{Riyadh}/specialists/{yara}/specializations",
            new { specializationIds = new[] { s.Autism } }, HttpStatusCode.OK);

        Assert.Equal([("yara", true), ("Mohamed Al-Otaibi", false), ("basma", false)],
            (await CandidatesAsync(sara, w.Student)).Select(c => (Text(c.GetProperty("user"), "fullName"), c.GetProperty("matches").GetBoolean())));
        JsonElement page = await AddMemberAsync(sara, w.Student, yara);
        Assert.Equal((yara, false, "AUTISM"), Mark(Assert.Single(Members(page))));
        Assert.Equal([("AUTISM", true), ("BEHAVIOUR", false)], Required(page));
    }

    [Fact]
    public async Task TheHeadSupervisor_SetsTheCareTeamInAnyBranch_AndASupervisorOnlyInTheirOwn()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid inJeddah = await RegisterAsync(w.Ahmed, Jeddah, "1800000002");
        Guid jeddahs = await CreateUserAsync(w.Ahmed, "jeddahs", Teacher, Jeddah);
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);

        foreach ((Guid student, Guid member) in new[] { (w.Student, mohamed), (inJeddah, jeddahs) })
        {
            JsonElement page = await AddMemberAsync(w.Layla, student, member);
            Assert.Equal((true, true, true), May(page));
            Assert.Equal(HttpStatusCode.OK, (await RemoveAsync(w.Layla, student, member)).StatusCode);
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.care_team.not_member", RemoveAsync(w.Layla, student, member));
        }

        await AddMemberAsync(w.Huda, w.Student, mohamed);
        await AssertOutsideAsync(w.Omar, w.Student, mohamed);
        Assert.Single(Members(await GetAsync(w.Huda, TeamOf(w.Student))));
    }

    [Fact]
    public async Task ASpecialistOnTheCareTeam_AddsAMedicalDiagnosis_AndATeacherOnlyReads()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.Autism);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", Teacher, Riyadh);
        using HttpClient both = await StaffAsync(w.Ahmed, "both", Teacher, Riyadh);
        Guid bothId = await Factory.UserIdAsync("both@masara.test");
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, bothId, await Factory.RoleIdAsync(Specialist), Riyadh)).StatusCode);
        foreach (Guid member in new[] { await Factory.UserIdAsync(ApiFactory.Mohamed), await Factory.UserIdAsync("teacher@masara.test"), bothId })
        {
            await AddMemberAsync(w.Huda, w.Student, member);
        }

        using HttpClient sara = await SaraAsync();
        foreach ((HttpClient reader, bool canAdd, bool canEdit) in new[] { (w.Huda, true, true), (mohamed, true, false), (both, true, false), (teacher, false, false), (sara, false, false) })
        {
            JsonElement page = await GetAsync(reader, RecordsOf(w.Student));
            Assert.Equal((canAdd, canEdit), (page.GetProperty("canAdd").GetBoolean(), page.GetProperty("canEdit").GetBoolean()));
            Assert.Contains(page.GetProperty("medicalDiagnoses").EnumerateArray(), r => Id(r) == Id(record));
        }

        const string supervisorOnly = "diagnosis.medical_diagnoses.supervisor_only";
        JsonElement added = await AddDiagnosisAsync(mohamed, w.Student, w.Catalog.HearingLoss);
        Assert.Equal("Mohamed Al-Otaibi", Text(added.GetProperty("enteredBy"), "fullName"));
        await AddDiagnosisAsync(both, w.Student, w.Catalog.Adhd);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, supervisorOnly,
            SendVersionedAsync(teacher, HttpMethod.Post, RecordsOf(w.Student), new { diagnosisId = w.Catalog.Adhd }, null));

        // Adding is all a specialist does: what is there, and the care team, are not theirs to change.
        foreach (HttpClient member in new[] { mohamed, both, teacher })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, supervisorOnly,
                SendVersionedAsync(member, HttpMethod.Post, $"{Diagnosis}/medical-diagnoses/{Id(added)}/no-longer-applies", null, null));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, supervisorOnly,
                SendVersionedAsync(member, HttpMethod.Put, $"{Diagnosis}/students/{w.Student}/facts", new { noorCategory = "أ" }, null));
            await AssertMayNotChangeTeamAsync(member, w.Student, bothId);
        }

        Assert.Equal(3, (await GetAsync(w.Huda, RecordsOf(w.Student))).GetProperty("medicalDiagnoses").GetArrayLength());
        Assert.Equal(3, Members(await GetAsync(w.Huda, TeamOf(w.Student))).Length);
    }

    [Fact]
    public async Task EveryReaderOfTheStudent_ReadsTheReferralsAndEducationalDiagnoses_AndChangesNothing()
    {
        using DiagnosisWorld w = await WorldAsync();
        (Guid referral, Guid diagnosis) = await StartDiagnosisAsync(w.Huda, w.Student);
        Assert.Equal(HttpStatusCode.OK, (await SaveConsentAsync(w.Huda, diagnosis)).StatusCode);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", Teacher, Riyadh);
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        await AddMemberAsync(w.Huda, w.Student, mohamedId);
        await AddMemberAsync(w.Huda, w.Student, await Factory.UserIdAsync("teacher@masara.test"));
        Assert.True((await GetAsync(w.Huda, $"{Diagnosis}/educational-diagnoses/{diagnosis}")).GetProperty("canEdit").GetBoolean());

        foreach (HttpClient reader in new[] { mohamed, teacher, sara, nora, w.Ahmed })
        {
            JsonElement read = await GetAsync(reader, $"{Diagnosis}/referrals/{referral}");
            Assert.Equal((diagnosis, false), (read.GetProperty("educationalDiagnosisId").GetGuid(), read.GetProperty("canDecide").GetBoolean()));
            Assert.Equal(referral, Id(Assert.Single(await ItemsAsync(reader, $"{Diagnosis}/referrals?studentId={w.Student}"))));
            Assert.Empty(await ItemsAsync(reader, $"{Diagnosis}/referrals?studentId={w.Student}&branchId={Jeddah}"));
            Assert.Empty(await ItemsAsync(reader, $"{Diagnosis}/referrals"));
            foreach ((string decision, object? body) in new (string, object?)[] { ("accept", null), ("decline", new { reason = "لا" }) })
            {
                await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.referrals.supervisor_only",
                    SendVersionedAsync(reader, HttpMethod.Post, $"{Diagnosis}/referrals/{referral}/{decision}", body, null));
            }

            JsonElement listed = Assert.Single((await GetAsync(reader, EducationalOf(w.Student))).EnumerateArray());
            Assert.Equal("id purpose startedAt startedBy state", string.Join(' ', listed.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
            Assert.Equal((diagnosis, "FirstDiagnosis", "InProgress", "huda"),
                (Id(listed), Text(listed, "purpose"), Text(listed, "state"), Text(listed.GetProperty("startedBy"), "fullName")));

            string url = $"{Diagnosis}/educational-diagnoses/{diagnosis}";
            Assert.False((await GetAsync(reader, url)).GetProperty("canEdit").GetBoolean());
            Assert.Equal(Pdf, await (await reader.GetAsync(TestApi.Url($"{url}/consent/file"))).Content.ReadAsByteArrayAsync());
            const string supervisorOnly = "diagnosis.educational_diagnoses.supervisor_only";
            await AssertRefusedAsync(HttpStatusCode.Forbidden, supervisorOnly,
                SendVersionedAsync(reader, HttpMethod.Put, $"{url}/tell-guardian", new { tellGuardian = false }, null));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, supervisorOnly, SaveConsentAsync(reader, diagnosis));
        }

        // They read the care team too. Only the Branch Manager among them adds to it.
        foreach (HttpClient reader in new[] { nora, w.Ahmed })
        {
            JsonElement page = await GetAsync(reader, TeamOf(w.Student));
            Assert.Equal((2, (false, false, false)), (Members(page).Length, May(page)));
            await AssertMayNotChangeTeamAsync(reader, w.Student, mohamedId);
        }

        JsonElement unchanged = await GetAsync(w.Huda, $"{Diagnosis}/educational-diagnoses/{diagnosis}");
        Assert.Equal(JsonValueKind.Null, unchanged.GetProperty("tellGuardian").ValueKind);
    }

    [Fact]
    public async Task WithoutBeingOnTheCareTeam_ATeacherOfTheGroupAndAMatchingSpecialist_SeeNothing()
    {
        using DiagnosisWorld w = await WorldAsync();
        Specializations s = await RequireSpecializationsAsync(w);
        JsonElement record = await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.Autism);
        SchoolWorld school = await SchoolWorld.CreateAsync(w.Ahmed, Riyadh, Jeddah);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/education/branches/{Riyadh}/assignments",
            new { userId = school.Noura, academicYearId = school.Year, kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA, role = "Lead" }, HttpStatusCode.Created);
        using HttpClient noura = await school.NouraAsync(Factory, Riyadh);
        Guid matching = await StaffWithAsync(w, "matching", [Teacher, Specialist], s.Autism);
        using HttpClient specialist = await SignInNewUserAsync("matching", Riyadh);
        using HttpClient admin = await AdminAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        (Guid referral, Guid diagnosis) = await StartDiagnosisAsync(w.Huda, w.Student);

        foreach (HttpClient outsider in new[] { noura, specialist, admin, guardian, w.Omar })
        {
            await AssertSeesNothingAsync(outsider, w.Student, matching, record, referral, diagnosis);
        }
    }

    [Fact]
    public async Task MyStudents_AreThoseWhoseCareTeamIAmOn_FromTheMomentIAmAdded()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid second = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        using HttpClient mohamed = await MohamedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Assert.Empty(await ItemsAsync(mohamed, MyStudents));

        await AddMemberAsync(w.Huda, w.Student, mohamedId);
        await AddMemberAsync(w.Layla, second, mohamedId);

        JsonElement[] mine = await ItemsAsync(mohamed, MyStudents);
        Assert.Equal([second, w.Student], mine.Select(m => Id(m.GetProperty("student"))));
        Assert.InRange(mine[0].GetProperty("addedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        JsonElement page = await GetAsync(mohamed, $"{MyStudents}?page=2&pageSize=1");
        Assert.Equal((2, 2, 1), (page.GetProperty("totalCount").GetInt32(), page.GetProperty("page").GetInt32(), page.GetProperty("pageSize").GetInt32()));
        Assert.Equal(w.Student, Id(Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("student")));

        // Supervising a student is not being on their care team.
        Assert.Empty(await ItemsAsync(w.Huda, MyStudents));
        await RemoveAsync(w.Huda, second, mohamedId);
        Assert.Equal([w.Student], (await ItemsAsync(mohamed, MyStudents)).Select(m => Id(m.GetProperty("student"))));
    }

    [Fact]
    public async Task WhenTheStudentMovesBranch_TheOldBranchsMembersHaveNoAccess()
    {
        using DiagnosisWorld w = await WorldAsync();
        Specializations s = await RequireSpecializationsAsync(w);
        await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.HearingLoss);
        Guid member = await StaffWithAsync(w, "member", [Teacher], s.Hearing);
        using HttpClient client = await SignInNewUserAsync("member", Riyadh);
        Assert.Equal([("HEARING-T", true)], Required(await AddMemberAsync(w.Huda, w.Student, member)));
        await GetAsync(client, RecordsOf(w.Student));

        await MoveToJeddahAsync(w.Ahmed, w.Student);

        await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, client.GetAsync(TestApi.Url(RecordsOf(w.Student))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, client.GetAsync(TestApi.Url(TeamOf(w.Student))));
        Assert.Empty(await ItemsAsync(client, MyStudents));

        // The new branch's Supervisor sees who is still on the team, that they cover nothing, and removes them.
        JsonElement page = await GetAsync(w.Omar, TeamOf(w.Student));
        Assert.Equal(member, Id(Assert.Single(Members(page)).GetProperty("user")));
        Assert.Equal([("HEARING-T", false)], Required(page));
        Assert.Equal(HttpStatusCode.OK, (await RemoveAsync(w.Omar, w.Student, member)).StatusCode);
    }

    [Fact]
    public async Task AMemberWhoNoLongerWorksInTheBranch_HasNoAccess()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient mohamed = await MohamedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        await AddMemberAsync(w.Huda, w.Student, mohamedId);
        await GetAsync(mohamed, RecordsOf(w.Student));

        // He stays a specialist in Dammam, and gets another role in Riyadh.
        await UnassignAsync(w.Ahmed, mohamedId, Specialist, Riyadh);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, mohamedId, await Factory.RoleIdAsync("administrative_staff"), Riyadh)).StatusCode);

        await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, mohamed.GetAsync(TestApi.Url(RecordsOf(w.Student))));
        Assert.Empty(await ItemsAsync(mohamed, MyStudents));

        // Working in the branch again as a teacher, he reads and no longer adds.
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, mohamedId, await Factory.RoleIdAsync(Teacher), Riyadh)).StatusCode);
        Assert.False((await GetAsync(mohamed, RecordsOf(w.Student))).GetProperty("canAdd").GetBoolean());
    }

    [Fact]
    public async Task LeavingTheCareTeam_IsKeptAsHistory_AndWhatTheMemberEnteredStaysUnderTheirName()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient mohamed = await MohamedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        await AddMemberAsync(w.Huda, w.Student, mohamedId);
        JsonElement record = await AddDiagnosisAsync(mohamed, w.Student, w.Catalog.Autism);
        Guid first = await Factory.ScalarAsync<Guid>("select \"Id\" from diagnosis.student_care_team_members");

        await RemoveAsync(w.Layla, w.Student, mohamedId);
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_diagnoses.not_found",
            SendVersionedAsync(mohamed, HttpMethod.Post, $"{Diagnosis}/medical-diagnoses/{Id(record)}/no-longer-applies", null, null));
        await AddMemberAsync(w.Layla, w.Student, mohamedId);

        JsonElement kept = Assert.Single((await GetAsync(w.Huda, RecordsOf(w.Student))).GetProperty("medicalDiagnoses").EnumerateArray());
        Assert.Equal("Mohamed Al-Otaibi", Text(kept.GetProperty("enteredBy"), "fullName"));
        Assert.Equal(2L, await Factory.ScalarAsync<long>("select count(*) from diagnosis.student_care_team_members"));
        Assert.Equal("layla@masara.test", await Factory.ScalarAsync<string>(
            """select u."Email" from diagnosis.student_care_team_members m join identity.users u on u."Id" = m."RemovedBy" where m."Id" = @first and m."RemovedAt" is not null""",
            ("first", first)));

        JsonElement[] entries = await ItemsAsync(w.Ahmed, $"/api/v1/audit?entity=CareTeamMember&entityId={first}");
        Assert.Equal([("Create", "huda@masara.test"), ("Update", "layla@masara.test")],
            entries.Select(e => (Text(e, "action"), Text(e, "userEmail"))).OrderBy(e => e.Item1, StringComparer.Ordinal));
        Assert.All(entries, e => Assert.InRange(
            e.GetProperty("timestamp").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5)));
        JsonElement created = entries.Single(e => Text(e, "action") == "Create").GetProperty("newValues");
        Assert.Equal((w.Student, mohamedId), (created.GetProperty("StudentId").GetGuid(), created.GetProperty("UserId").GetGuid()));
    }

    [Fact]
    public async Task ABranchManager_SeesTheCareTeamsThatMissARequiredSpecialization_UntilItIsCovered()
    {
        using DiagnosisWorld w = await WorldAsync();
        Specializations s = await RequireSpecializationsAsync(w);
        await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        Guid left = await RegisterAsync(w.Ahmed, Riyadh, "1800000003");
        Guid inJeddah = await RegisterAsync(w.Ahmed, Jeddah, "1800000004");
        await AddDiagnosisAsync(w.Huda, w.Student, w.Catalog.Autism);
        await AddDiagnosisAsync(w.Huda, left, w.Catalog.Autism);
        await AddDiagnosisAsync(w.Omar, inJeddah, w.Catalog.HearingLoss);
        await SendAsync(w.Ahmed, HttpMethod.Put, $"{Students}/{left}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);
        Guid autism = await StaffWithAsync(w, "autism", [Teacher], s.Autism);
        Guid behaviour = await StaffWithAsync(w, "behaviour", [Teacher], s.Behaviour);
        using HttpClient sara = await SaraAsync();
        await CreateUserAsync(w.Ahmed, "manal", BranchManager, Riyadh, Jeddah);
        using HttpClient manal = await SignInNewUserAsync("manal", Riyadh);

        Assert.Equal([(w.Student, 2)], await UncoveredAsync(sara));
        Assert.Equal(new[] { (w.Student, 2), (inJeddah, 1) }.Order(), (await UncoveredAsync(manal)).Order());
        await AddMemberAsync(sara, w.Student, autism);
        Assert.Equal([(w.Student, 1)], await UncoveredAsync(sara));
        await AddMemberAsync(sara, w.Student, behaviour);
        Assert.Empty(await UncoveredAsync(sara));

        // Someone who no longer works in the branch covers nothing.
        await UnassignAsync(w.Ahmed, behaviour, Teacher, Riyadh);
        Assert.Equal([(w.Student, 1)], await UncoveredAsync(sara));

        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient admin = await AdminAsync();
        foreach (HttpClient other in new[] { w.Huda, w.Layla, w.Ahmed, nora, mohamed, admin })
        {
            Assert.Empty(await UncoveredAsync(other));
        }
    }

    [Fact]
    public async Task TheListOfUncoveredCareTeams_AsksTheSameQueries_HoweverManyStudentsThereAre()
    {
        using DiagnosisWorld w = await WorldAsync();
        Specializations s = await RequireSpecializationsAsync(w);
        Guid member = await StaffWithAsync(w, "member", [Teacher], s.Autism);
        using HttpClient sara = await SaraAsync();
        async Task AddStudentAsync(Guid student)
        {
            await AddDiagnosisAsync(w.Huda, student, w.Catalog.Autism);
            await AddMemberAsync(w.Huda, student, member);
        }

        await AddStudentAsync(w.Student);
        await UncoveredAsync(sara);
        using QueryCounter queries = new();
        Assert.Single(await UncoveredAsync(sara));
        int forOne = queries.Count;
        foreach (string idNumber in new[] { "1800000002", "1800000003", "1800000004" })
        {
            await AddStudentAsync(await RegisterAsync(w.Ahmed, Riyadh, idNumber));
        }

        // Once before it counts: the check of her session is cached for a few seconds only.
        await UncoveredAsync(sara);
        queries.Reset();
        Assert.Equal(4, (await UncoveredAsync(sara)).Length);
        Assert.Equal(forOne, queries.Count);
    }

    private const string MyStudents = $"{Diagnosis}/care-team/my-students";

    private static async Task<(Guid Student, int Missing)[]> UncoveredAsync(HttpClient client) =>
        [.. (await GetAsync(client, $"{Diagnosis}/care-team/uncovered")).EnumerateArray()
            .Select(u => (Id(u.GetProperty("student")), u.GetProperty("missingCount").GetInt32()))];

    private async Task UnassignAsync(HttpClient ahmed, Guid user, string role, Guid branch)
    {
        Guid assignment = await Factory.ScalarAsync<Guid>(
            """select "Id" from identity.user_role_assignments where "UserId" = @user and "RoleId" = @role and "ScopeId" = @branch""",
            ("user", user), ("role", await Factory.RoleIdAsync(role)), ("branch", branch));
        await SendAsync(ahmed, HttpMethod.Delete, $"/api/v1/identity/users/{user}/access/{assignment}", null, HttpStatusCode.NoContent);
    }

    /// <summary>Every request about the student is answered as if they did not exist.</summary>
    private static async Task AssertSeesNothingAsync(HttpClient client, Guid student, Guid member, JsonElement record, Guid referral, Guid diagnosis)
    {
        await AssertOutsideAsync(client, student, member);
        foreach ((string url, string code) in new[]
        {
            (RecordsOf(student), NoStudent), (EducationalOf(student), NoStudent), ($"{Diagnosis}/referrals/{referral}", "diagnosis.referrals.not_found"),
            ($"{Diagnosis}/educational-diagnoses/{diagnosis}", "diagnosis.educational_diagnoses.not_found"),
            ($"{Diagnosis}/educational-diagnoses/{diagnosis}/consent/file", "diagnosis.educational_diagnoses.not_found"),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, code, client.GetAsync(TestApi.Url(url)));
        }

        Assert.Empty(await ItemsAsync(client, $"{Diagnosis}/referrals?studentId={student}"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent,
            SendVersionedAsync(client, HttpMethod.Post, RecordsOf(student), new { diagnosisId = Id(record.GetProperty("diagnosis")) }, null));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_diagnoses.not_found",
            SendVersionedAsync(client, HttpMethod.Post, $"{Diagnosis}/medical-diagnoses/{Id(record)}/no-longer-applies", null, null));
    }

    private static async Task AssertMayNotChangeTeamAsync(HttpClient reader, Guid student, Guid member)
    {
        const string notAllowed = "diagnosis.care_team.not_allowed";
        await AssertRefusedAsync(HttpStatusCode.Forbidden, notAllowed, TryAddAsync(reader, student, member));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, notAllowed, RemoveAsync(reader, student, member));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, notAllowed, reader.GetAsync(TestApi.Url($"{TeamOf(student)}/candidates")));
    }

    /// <summary>A referral of the sender for the student, accepted, and the educational diagnosis it started.</summary>
    private static async Task<(Guid Referral, Guid Diagnosis)> StartDiagnosisAsync(HttpClient supervisor, Guid student)
    {
        Guid referral = Id(await SendAsync(supervisor, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = student, report = "لا يتابع الدرس." }, HttpStatusCode.Created));
        JsonElement accepted = await SendAsync(supervisor, HttpMethod.Post, $"{Diagnosis}/referrals/{referral}/accept", null, HttpStatusCode.OK);
        return (referral, accepted.GetProperty("educationalDiagnosisId").GetGuid());
    }

    private static async Task<HttpResponseMessage> SaveConsentAsync(HttpClient client, Guid diagnosis)
    {
        using MultipartFormDataContent form = new() { { new StringContent("2026-10-01"), "consentDate" }, { new ByteArrayContent(Pdf), "file", "consent.pdf" } };
        return await client.PutAsync(TestApi.Url($"{Diagnosis}/educational-diagnoses/{diagnosis}/consent"), form);
    }

    private static string EducationalOf(Guid student) => $"{Diagnosis}/students/{student}/educational-diagnoses";

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string url) =>
        [.. (await GetAsync(client, url)).GetProperty("items").EnumerateArray()];

    /// <summary>The care team does not exist for them: neither to read nor to change.</summary>
    private static async Task AssertOutsideAsync(HttpClient client, Guid student, Guid member)
    {
        foreach (string url in new[] { TeamOf(student), $"{TeamOf(student)}/candidates" })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, client.GetAsync(TestApi.Url(url)));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, TryAddAsync(client, student, member));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoStudent, RemoveAsync(client, student, member));
    }

    /// <summary>Autism requires AUTISM, its category BEHAVIOUR, and hearing loss HEARING-T.</summary>
    private static async Task<Specializations> RequireSpecializationsAsync(DiagnosisWorld w)
    {
        async Task<Guid> RequireAsync(string medical, string code)
        {
            Guid id = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/specializations", new { code, nameAr = code, nameEn = code }, HttpStatusCode.Created));
            await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/{medical}/links/{id}", null, HttpStatusCode.OK);
            return id;
        }

        return new Specializations(
            await RequireAsync($"medical-diagnoses/{w.Catalog.Autism}", "AUTISM"), await RequireAsync($"medical-categories/{w.Catalog.Developmental}", "BEHAVIOUR"),
            await RequireAsync($"medical-diagnoses/{w.Catalog.HearingLoss}", "HEARING-T"));
    }

    /// <summary>A staff member of Riyadh with these roles there and these specializations.</summary>
    private async Task<Guid> StaffWithAsync(DiagnosisWorld w, string name, string[] roles, params Guid[] specializationIds)
    {
        Guid user = await CreateUserAsync(w.Ahmed, name, roles[0], Riyadh);
        foreach (string role in roles[1..])
        {
            Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, user, await Factory.RoleIdAsync(role), Riyadh)).StatusCode);
        }

        await SendAsync(w.Ahmed, HttpMethod.Put, $"/api/v1/education/branches/{Riyadh}/teachers/{user}/specialization", new { specializationIds }, HttpStatusCode.OK);
        return user;
    }

    private static Task<JsonElement> AddDiagnosisAsync(HttpClient client, Guid student, Guid diagnosisId) =>
        SendAsync(client, HttpMethod.Post, RecordsOf(student), new { diagnosisId }, HttpStatusCode.Created);

    private static async Task<JsonElement[]> CandidatesAsync(HttpClient client, Guid student, string? search = null) =>
        [.. (await GetAsync(client, $"{TeamOf(student)}/candidates?search={search}")).EnumerateArray()];

    private static Task<HttpResponseMessage> TryAddAsync(HttpClient client, Guid student, Guid? userId) =>
        SendVersionedAsync(client, HttpMethod.Post, TeamOf(student), new { userId }, null);

    private static Task<HttpResponseMessage> RemoveAsync(HttpClient client, Guid student, Guid userId) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{TeamOf(student)}/{userId}/remove", null, null);

    private static (string? Code, bool IsCovered)[] Required(JsonElement page) =>
        [.. page.GetProperty("requiredSpecializations").EnumerateArray().Select(r => (Text(r.GetProperty("specialization"), "code"), r.GetProperty("isCovered").GetBoolean()))];

    private static (Guid User, bool IsOutside, string Holds) Mark(JsonElement member) =>
        (Id(member.GetProperty("user")), member.GetProperty("isOutsideSpecialization").GetBoolean(),
            string.Join(' ', member.GetProperty("specializations").EnumerateArray().Select(s => Text(s, "code"))));

    private static (bool AddAnyone, bool AddMatching, bool Remove) May(JsonElement page) =>
        (page.GetProperty("canAddAnyone").GetBoolean(), page.GetProperty("canAddMatching").GetBoolean(), page.GetProperty("canRemove").GetBoolean());

    private sealed record Specializations(Guid Autism, Guid Behaviour, Guid Hearing);

    private Task<HttpClient> MohamedAsync() => Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

    private static string TeamOf(Guid student) => $"{Diagnosis}/students/{student}/care-team";

    private static Task<JsonElement> GetAsync(HttpClient client, string url) => SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    private static Task<JsonElement> AddMemberAsync(HttpClient client, Guid student, Guid userId) =>
        SendAsync(client, HttpMethod.Post, TeamOf(student), new { userId }, HttpStatusCode.Created);

    private static JsonElement[] Members(JsonElement page) => [.. page.GetProperty("members").EnumerateArray()];
}
