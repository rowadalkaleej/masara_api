using System.Net;
using System.Text.Json;
using Integration.Tests.Erasure;
using Students.Contracts.Erasure;

namespace Integration.Tests.Students;

/// <summary>The history of one student, for who may open the file and holds <c>audit.view</c>, both in the branch that the student is in now. All values are
/// made up.</summary>
public sealed class StudentHistoryTests(ApiFactory factory) : RecordHistoryTestBase(factory)
{
    private const string Students = "/api/v1/students";

    [Fact]
    public async Task WhoeverReadsTheWholeLog_FindsTheSameRowsHere()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1900000001");
        await RenameAsync(ahmed, student, "1900000001", "ماجد");

        JsonElement history = await ReadAsync(ahmed, History(student));

        Assert.Equal(["Update", "Create"], Actions(history));
        Assert.Equal("ماجد خالد محمد التجريبي", Rows(history)[0].GetProperty("newValues").GetProperty("FullNameAr").GetString());
        Assert.Equal(ApiFactory.Ahmed, Rows(history)[0].GetProperty("userEmail").GetString());
        Assert.Equal((await ReadAsync(ahmed, $"/api/v1/audit?entity=Student&entityId={student}")).GetRawText(), history.GetRawText());
    }

    /// <summary>Sara manages Riyadh and teaches in Jeddah. The branch she works in says nothing about the student.</summary>
    [Fact]
    public async Task TheManagerOfTheBranch_ReadsIt_WhicheverBranchTheyWorkIn()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1900000002");

        foreach (Guid? branch in new Guid?[] { Riyadh, Jeddah, null })
        {
            sara.WorkIn(branch);
            Assert.Equal(["Create"], Actions(await ReadAsync(sara, History(student))));
        }
    }

    [Fact]
    public async Task WhoeverMayNotReadIt_GetsTheAnswerForAStudentWhoIsNotThere()
    {
        using HttpClient ahmed = await AhmedAsync();
        (Guid student, _) = await GuardianBranchesTests.ChildOfNewGuardianAsync(ahmed, Riyadh);

        await AssertItTakesBothPermissionsInItsBranchAsync(ahmed, "students.students.view", $"{Students}/{student}", History, student);
    }

    [Fact]
    public async Task TheHeadSupervisor_ReadsIt_WhileTheBranchIsActive()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1900000003");

        await AssertTheHeadSupervisorReadsItWhileTheBranchIsActiveAsync(ahmed, "Student", "students", History, student);
    }

    /// <summary>The same rule as for the file: who sees only the students they teach this term reads the history of those, and of no other.</summary>
    [Fact]
    public async Task WhoeverSeesOnlyTheirAssignedStudents_ReadsTheHistoryOfThose()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid taught = await RegisterWithGuardianAsync(ahmed, "1900000004");
        Guid other = await RegisterWithGuardianAsync(ahmed, "1900000005");
        foreach ((Guid student, Guid group) in new[] { (taught, w.GroupA), (other, w.GroupB) })
        {
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments",
                new { academicYearId = w.Year, gradeId = w.G1, groupId = group }, HttpStatusCode.Created);
        }

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{Riyadh}/assignments", new
        {
            userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Math, groupId = w.GroupA, role = "Lead",
        }, HttpStatusCode.Created);
        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);
        string hidden = await RefusalAsync(noura, $"{Students}/{other}");
        Assert.Equal(HttpStatusCode.OK, (await noura.GetAsync(TestApi.Url($"{Students}/{taught}"))).StatusCode);
        Assert.Equal(hidden, await RefusalAsync(noura, History(taught)));

        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, w.Noura, await RoleAsync(ahmed, ViewLog), Riyadh)).StatusCode);

        Assert.Equal("Create", Actions(await ReadAsync(noura, History(taught)))[^1]);
        Assert.Equal(hidden, await RefusalAsync(noura, History(other)));
    }

    [Fact]
    public async Task AfterAMoveToAnotherBranch_ThatBranchReadsAllOfIt_AndTheOneBeforeNothing()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await RegisterWithGuardianAsync(sara, "1900000006");
        using HttpClient huda = await StaffAsync(ahmed, "huda", "administrative_staff", Riyadh);
        await RenameAsync(huda, student, "1900000006", "ماجد");
        Guid[] before = [.. Rows(await ReadAsync(sara, History(student))).Select(r => r.GetProperty("id").GetGuid())];
        using HttpClient managerOfJeddah = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);
        string hidden = await RefusalAsync(managerOfJeddah, History(student));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ }, HttpStatusCode.OK);

        JsonElement[] after = Rows(await ReadAsync(managerOfJeddah, History(student)));
        JsonElement moved = after.Single(r => r.GetProperty("changedColumns").EnumerateArray().Any(c => c.GetString() == "BranchId"));
        Assert.Equal((Riyadh, Jeddah),
            (moved.GetProperty("oldValues").GetProperty("BranchId").GetGuid(), moved.GetProperty("newValues").GetProperty("BranchId").GetGuid()));
        Assert.Equal(before, after[^before.Length..].Select(r => r.GetProperty("id").GetGuid()));
        // Sara works in Jeddah too, as a teacher. Huda is staff of the former branch alone.
        Assert.Equal(["hidden", ApiFactory.Sara, ApiFactory.Sara], (await MadeByAsync(managerOfJeddah, History(student)))[^3..]);
        Assert.Equal(["huda@masara.test", ApiFactory.Sara, ApiFactory.Sara], (await MadeByAsync(ahmed, History(student)))[^3..]);
        Assert.Equal(hidden, await RefusalAsync(sara, History(student)));
    }

    /// <summary>The reader learns who made a change of an account that they find among the users, and of whoever works in the branch now.</summary>
    [Fact]
    public async Task WhoMadeAChange_IsToldOfAnAccountThatTheReaderCanOpen_AndOfWhoWorksInTheBranchNow()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(ahmed, "1900000009");
        using HttpClient huda = await StaffAsync(ahmed, "huda", "administrative_staff", Riyadh);
        await RenameAsync(sara, student, "1900000009", "ماجد");
        await RenameAsync(huda, student, "1900000009", "فهد");
        await ChangeByAJobAsync("Student", "students", student);

        Assert.Equal(["nobody", "huda@masara.test", ApiFactory.Sara, "hidden"], await MadeByAsync(sara, History(student)));
        Assert.Equal(["nobody", "huda@masara.test", ApiFactory.Sara, ApiFactory.Ahmed], await MadeByAsync(ahmed, History(student)));
        // Who may not list users, as a Supervisor, can open nobody's account but their own.
        using HttpClient supervisor = await StaffAsync(ahmed, "supervisor", "branch_special_education_supervisor", Riyadh);
        Assert.Equal(["nobody", "huda@masara.test", ApiFactory.Sara, "hidden"], await MadeByAsync(supervisor, History(student)));
        using HttpClient editor = await HolderAsync(ahmed, "editor", (Riyadh, ["students.students.view", "students.students.manage", ViewLog]));
        await RenameAsync(editor, student, "1900000009", "سعد");
        Assert.Equal(["editor@masara.test", "nobody", "huda@masara.test", ApiFactory.Sara, "hidden"], await MadeByAsync(editor, History(student)));
    }

    /// <summary>Not a colleague whose last role was removed, not the staff of the former branch, and no guardian.</summary>
    [Fact]
    public async Task ASupervisor_IsToldOfAChangeOnlyByWhoWorksInTheBranchOfTheStudentNow()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await RegisterWithGuardianAsync(ahmed, "1900000011");
        Guid hudaId = await CreateUserAsync(ahmed, "huda", "administrative_staff", Riyadh);
        using HttpClient huda = await SignInNewUserAsync("huda", Riyadh);
        await RenameAsync(huda, student, "1900000011", "ماجد");
        await CreateUserAsync(ahmed, "reem", "administrative_staff", Riyadh, Jeddah);
        using HttpClient reem = await SignInNewUserAsync("reem", Riyadh);
        await RenameAsync(reem, student, "1900000011", "فهد");
        await CreateUserAsync(ahmed, "omar", "administrative_staff", Riyadh);
        using HttpClient omar = await SignInNewUserAsync("omar", Riyadh);
        await RenameAsync(omar, student, "1900000011", "سعد");
        string father = await ChangeByTheGuardianAsync(student);
        using HttpClient supervisor = await StaffAsync(ahmed, "supervisor", "branch_special_education_supervisor", Riyadh);
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        const string Huda = "huda@masara.test", Reem = "reem@masara.test", Omar = "omar@masara.test";
        // Registering with a guardian leaves two rows.
        Assert.Equal(["hidden", Omar, Reem, Huda, "hidden", "hidden"], await MadeByAsync(supervisor, History(student)));

        await TakeRolesAsync(hudaId);

        Assert.Equal(["hidden", Omar, Reem, "hidden", "hidden", "hidden"], await MadeByAsync(supervisor, History(student)));
        Assert.Equal(["hidden", Omar, Reem, "hidden", "hidden", "hidden"], await MadeByAsync(sara, History(student)));
        // Who appoints Supervisors finds the staff without a role too. Who sees every user sees everybody.
        Assert.Equal(["hidden", Omar, Reem, Huda, ApiFactory.Ahmed, ApiFactory.Ahmed], await MadeByAsync(layla, History(student)));
        Assert.Equal([father, Omar, Reem, Huda, ApiFactory.Ahmed, ApiFactory.Ahmed], await MadeByAsync(ahmed, History(student)));

        // A deactivated colleague keeps the role, and the name.
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/identity/users/{await Factory.UserIdAsync(Omar)}/deactivate", null, HttpStatusCode.NoContent);
        Assert.Equal(["hidden", Omar, Reem, "hidden", "hidden", "hidden"], await MadeByAsync(supervisor, History(student)));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ }, HttpStatusCode.OK);

        using HttpClient inJeddah = await StaffAsync(ahmed, "supervisor-jeddah", "branch_special_education_supervisor", Jeddah);
        Assert.Equal(["hidden", "hidden", Reem, "hidden", "hidden", "hidden"], (await MadeByAsync(inJeddah, History(student)))[^6..]);
    }

    /// <summary>A former colleague who is only a guardian now is no staff any more, with access or without, and also after they were taken off the student.</summary>
    [Fact]
    public async Task AHeadSupervisor_IsNotToldOfAFormerColleague_WhoIsOnlyAGuardianNow()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        Guid student = await RegisterWithGuardianAsync(ahmed, "1900000012");
        Guid omar = await CreateUserAsync(ahmed, "omar", "administrative_staff", Riyadh);
        using HttpClient byOmar = await SignInNewUserAsync("omar", Riyadh);
        await RenameAsync(byOmar, student, "1900000012", "ماجد");
        Guid reem = await CreateUserAsync(ahmed, "reem", "administrative_staff", Riyadh);
        using HttpClient byReem = await SignInNewUserAsync("reem", Riyadh);
        await RenameAsync(byReem, student, "1900000012", "فهد");
        await TakeRolesAsync(omar);
        await TakeRolesAsync(reem);
        Assert.Equal(["reem@masara.test", "omar@masara.test"], (await MadeByAsync(layla, History(student)))[..2]);

        await FamilyTests.AddGuardianAsync(ahmed, student, new { userId = omar, link = new { relation = "Mother", hasAccess = false } });
        await FamilyTests.AddGuardianAsync(ahmed, student, new { userId = reem, link = new { relation = "Grandmother", hasAccess = true } });
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Students}/{student}/parents/{reem}", null, HttpStatusCode.NoContent);

        Assert.Equal(["hidden", "hidden"], (await MadeByAsync(layla, History(student)))[..2]);
        Assert.Equal(["reem@masara.test", "omar@masara.test"], (await MadeByAsync(ahmed, History(student)))[..2]);
    }

    /// <summary>Huda works in Jeddah alone now. Who manages both branches can open her account, and a Supervisor in Riyadh cannot.</summary>
    [Fact]
    public async Task WhoManagesTwoBranches_IsToldOfTheStaffOfBoth()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1900000013");
        Guid huda = await CreateUserAsync(ahmed, "huda", "administrative_staff", Riyadh, Jeddah);
        using HttpClient byHuda = await SignInNewUserAsync("huda", Riyadh);
        await RenameAsync(byHuda, student, "1900000013", "ماجد");
        await TakeRolesAsync(huda, Riyadh);
        await CreateUserAsync(ahmed, "manager", "branch_manager", Riyadh, Jeddah);
        using HttpClient manager = await SignInNewUserAsync("manager", Riyadh);
        using HttpClient supervisor = await StaffAsync(ahmed, "supervisor", "branch_special_education_supervisor", Riyadh);

        Assert.Equal(["huda@masara.test", "hidden"], await MadeByAsync(manager, History(student)));
        Assert.Equal(["hidden", "hidden"], await MadeByAsync(supervisor, History(student)));
    }

    /// <summary>The role is for the whole organization, so no branch names its holder as one of the staff.</summary>
    [Fact]
    public async Task EverybodyIsToldOfTheirOwnChanges()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1900000014");
        Guid role = await RoleOfLevelAsync(ahmed, "platform", "students.students.view", "students.students.manage", ViewLog);
        await CreateUserAsync(ahmed, "editor", (role, null));
        using HttpClient editor = await SignInNewUserAsync("editor");
        await RenameAsync(editor, student, "1900000014", "ماجد");

        Assert.Equal(["editor@masara.test", "hidden"], await MadeByAsync(editor, History(student)));
    }

    /// <summary>The assignment stays, and grants nothing.</summary>
    [Fact]
    public async Task ARoleThatWasDeactivated_IsNoRoleInTheBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1900000015");
        using HttpClient omar = await StaffAsync(ahmed, "omar", "administrative_staff", Riyadh);
        await RenameAsync(omar, student, "1900000015", "ماجد");
        using HttpClient supervisor = await StaffAsync(ahmed, "supervisor", "branch_special_education_supervisor", Riyadh);
        Assert.Equal(["omar@masara.test", "hidden"], await MadeByAsync(supervisor, History(student)));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post,
            $"/api/v1/identity/roles/{await Factory.RoleIdAsync("administrative_staff")}/deactivate", null, HttpStatusCode.NoContent);

        Assert.Equal(["hidden", "hidden"], await MadeByAsync(supervisor, History(student)));
    }

    /// <summary>What Diagnosis keeps once for a student has the id of the student too, and another module could have an entity of the same name.</summary>
    [Fact]
    public async Task ItHasTheRowsOfTheStudentAlone_WithoutWhatTheLogLeavesOut()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1900000007");
        using HttpClient huda = await StaffAsync(ahmed, "huda", "branch_special_education_supervisor", Riyadh);
        await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"/api/v1/diagnosis/students/{student}/facts",
            new { disabilityCardExpiry = "2031-05-06" }, HttpStatusCode.OK);
        await Factory.ExecuteAsync("""
            insert into shared.audit_logs (id, action, entity_name, entity_id, module, timestamp) values (gen_random_uuid(), 1, 'Student', @id, 'diagnosis', now())
            """, ("id", student.ToString()));
        Assert.Equal(["StudentFacts diagnosis", "Student diagnosis", "Student students"], await Factory.ScalarAsync<string[]>(
            "select array_agg(entity_name || ' ' || module order by module, entity_name desc) from shared.audit_logs where entity_id = @id", ("id", student.ToString())));

        JsonElement created = Assert.Single(Rows(await ReadAsync(sara, History(student))));

        Assert.Equal(("Student", "students"), (created.GetProperty("entityName").GetString(), created.GetProperty("module").GetString()));
        Assert.Equal("***", created.GetProperty("newValues").GetProperty("IdNumber").GetString());
        Assert.DoesNotContain("1900000007", created.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>While the medical records stay, so does the file, which can be opened. Its history went with the rest.</summary>
    [Fact]
    public async Task OfAStudentWhoWasErased_ItIsEmpty_WhileTheMedicalRecordsStay()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1900000010");
        await RenameAsync(sara, student, "1900000010", "ماجد");
        await SchoolWorld.SendAsync(sara, HttpMethod.Put, $"{Students}/{student}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);
        Assert.Equal(["Update", "Update", "Create"], Actions(await ReadAsync(sara, History(student))));

        await Factory.Services.EraseAsync(student, ErasureParts.Rest);

        await ReadAsync(sara, $"{Students}/{student}");
        JsonElement history = await ReadAsync(sara, History(student));
        Assert.Empty(Rows(history));
        Assert.Equal((1, 20, 0), Paging(history));

        await Factory.Services.EraseAsync(student, ErasureParts.Medical);

        Assert.StartsWith("404 ", await RefusalAsync(sara, History(student)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItComesInPages()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1900000008");
        await RenameAsync(sara, student, "1900000008", "ماجد");
        await RenameAsync(sara, student, "1900000008", "فهد");

        JsonElement first = await ReadAsync(sara, $"{History(student)}?page=1&pageSize=2");
        JsonElement second = await ReadAsync(sara, $"{History(student)}?page=2&pageSize=2");

        Assert.Equal(((1, 2, 3), (2, 2, 3)), (Paging(first), Paging(second)));
        Assert.Equal(["فهد خالد محمد التجريبي", "ماجد خالد محمد التجريبي"],
            Rows(first).Select(r => r.GetProperty("newValues").GetProperty("FullNameAr").GetString()));
        Assert.Equal(["Create"], Actions(second));
        Assert.Equal((1, 20, 3), Paging(await ReadAsync(sara, History(student))));
        Assert.Equal((1, 100, 3), Paging(await ReadAsync(sara, $"{History(student)}?page=0&pageSize=1000")));
        Assert.Empty(Rows(await ReadAsync(sara, $"{History(student)}?page=3&pageSize=2")));
    }

    private static string History(Guid student) => $"{Students}/{student}/history";

    private async Task<Guid> RegisterAsync(HttpClient client, string idNumber) =>
        (await StudentFileTests.RegisterAsync(client, Riyadh, StudentFileTests.Student(await StudentFileTests.SaudiAsync(client), idNumber)))
            .GetProperty("id").GetGuid();

    private async Task<Guid> RegisterWithGuardianAsync(HttpClient client, string idNumber) =>
        (await StudentFileTests.RegisterWithGuardianAsync(client, Riyadh, await StudentFileTests.SaudiAsync(client), idNumber)).GetProperty("id").GetGuid();

    /// <summary>As if the guardian had changed something. Gives their e-mail address.</summary>
    private async Task<string> ChangeByTheGuardianAsync(Guid student)
    {
        await Factory.ExecuteAsync("""
            insert into shared.audit_logs (id, action, entity_name, entity_id, module, user_id, user_email, timestamp)
            select gen_random_uuid(), 2, 'Student', @text, 'students', u."Id"::text, u."Email", now()
            from students.student_guardians g join identity.users u on u."Id" = g."UserId" where g."StudentId" = @id
            """, ("text", student.ToString()), ("id", student));
        return await Factory.ScalarAsync<string>("""
            select u."Email" from students.student_guardians g join identity.users u on u."Id" = g."UserId" where g."StudentId" = @id
            """, ("id", student));
    }

    private static async Task RenameAsync(HttpClient client, Guid student, string idNumber, string first) =>
        await SchoolWorld.SendAsync(client, HttpMethod.Put, $"{Students}/{student}",
            StudentFileTests.Student(await StudentFileTests.SaudiAsync(client), idNumber, first), HttpStatusCode.OK);
}
