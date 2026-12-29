using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Students.Contracts;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// masara_docs issue 56: the special education supervisor role is split into Supervisor (one or more branches) and
/// Head Supervisor (every branch). Huda and Omar are Supervisors, Layla is the Head Supervisor. The student check
/// is asked through its contract, from the host's services (<c>ReferralTests</c> shows it over HTTP); the roles are
/// always given, removed and read over HTTP.
/// </summary>
public sealed class SupervisorRolesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Supervisor = "branch_special_education_supervisor";
    private const string HeadSupervisor = "special_education_supervisor";
    private const string Students = "/api/v1/students";
    private const string Scope = "/api/v1/identity/me/special-education-scope";
    private const string ExceedsScope = "identity.delegation.exceeds_scope";

    /// <summary>The catalog is shared by the whole organization, so a branch role may not change it.</summary>
    private static readonly string[] CatalogWide =
        ["catalog.definitions.review", "catalog.development.manage", "catalog.measurement.manage", "catalog.services.manage", "catalog.special_education.manage"];

    private static readonly string[] CatalogViewOnly = ["catalog.view"];
    private static readonly string[] HeadOnly = [.. CatalogWide, "configuration.guardian_portal.manage", "identity.supervisors.appoint"];

    /// <summary>The branch scheduling settings belong to the supervisors: no other role holds them, administrators included.</summary>
    private static readonly string[] SupervisorsOnly =
        ["education.branch_calendar.manage", "iep.absences.manage", "iep.class_schedules.manage", "iep.rooms.manage"];

    /// <summary>What the supervisors hold alone, the Head Supervisor's catalog, the referrals that the school's staff send, and
    /// editing the items of a diagnosis section, which administrators only grant.</summary>
    private static readonly string[] NotForAdministrators =
        [.. SupervisorsOnly, "catalog.special_education.manage", "diagnosis.referrals.send", "diagnosis.items.edit"];

    /// <summary>The Platform Administrator goes without these too.</summary>
    private static readonly string[] OrganizationAdministratorOnly = ["students.erasure.decide"];

    private static readonly string[] SupervisorDefaults =
    [
        .. SupervisorsOnly,
        "audit.view", "catalog.branch_services.view", "catalog.view", "configuration.settings.view", "diagnosis.referrals.send", "education.calendar.view",
        "education.groups.view", "education.structure.view", "organization.branches.view", "students.students.view",
    ];

    // The higher roles as they were before the split. A ticket that changes one on purpose changes it here too.
    private static readonly string[] BranchManagerDefaults =
    [
        "audit.view", "catalog.branch_services.manage", "catalog.branch_services.view", "catalog.view",
        "configuration.history.view", "configuration.settings.manage_branch_overrides", "configuration.settings.view",
        "diagnosis.referrals.send",
        "education.assignments.manage", "education.assignments.view", "education.assignments.view_assigned",
        "education.calendar.view", "education.groups.manage", "education.groups.view", "education.structure.view",
        "education.teachers.manage", "education.teachers.view",
        "identity.access.assign", "identity.roles.view", "identity.security_events.view", "identity.sessions.manage",
        "identity.users.activate", "identity.users.create", "identity.users.reset_password", "identity.users.update", "identity.users.view",
        "organization.branches.update", "organization.branches.view",
        "students.enrolments.manage", "students.erasure.request", "students.id_number.change", "students.parents.manage", "students.relations.manage",
        "students.relations.view", "students.results.approve", "students.scores.enter", "students.scores.enter_assigned",
        "students.scores.view", "students.students.manage", "students.students.suspend", "students.students.view", "students.students.view_assigned",
    ];

    private static readonly string[] AcademicCoordinatorDefaults =
    [
        "catalog.branch_services.view", "catalog.view", "configuration.settings.view",
        "education.assignments.manage", "education.assignments.view", "education.calendar.view", "education.groups.view",
        "education.structure.view", "education.teachers.manage", "education.teachers.view", "organization.branches.view",
        "students.relations.view", "students.results.approve", "students.scores.enter", "students.scores.view", "students.students.view",
    ];

    [Fact]
    [Trait("Category", "Lists")]
    public async Task BothRoles_AreSeeded_WithArabicAndEnglishNames_AndTheHeadAddsTheSharedCatalogAndAppointing()
    {
        using HttpClient ahmed = await AhmedAsync();

        JsonElement supervisor = await RoleAsync(ahmed, Supervisor);
        Assert.Equal("مشرف التربية الخاصة", supervisor.GetProperty("nameAr").GetString());
        Assert.Equal("Special Education Supervisor", supervisor.GetProperty("nameEn").GetString());
        Assert.Equal("branch", supervisor.GetProperty("level").GetString());

        JsonElement head = await RoleAsync(ahmed, HeadSupervisor);
        Assert.Equal("المشرف العام للتربية الخاصة", head.GetProperty("nameAr").GetString());
        Assert.Equal("Head Special Education Supervisor", head.GetProperty("nameEn").GetString());
        Assert.Equal("platform", head.GetProperty("level").GetString());

        Assert.Contains("students.students.view", Codes(supervisor));
        Assert.Equal(HeadOnly, Codes(head).Except(Codes(supervisor)));
        Assert.Empty(Codes(supervisor).Except(Codes(head)));
    }

    [Fact]
    public async Task TheSupervisorsPermissions_AreAllAllowedOnABranchRole_AndCanBeSavedUnchanged()
    {
        using HttpClient ahmed = await AhmedAsync();
        string[] permissions = Codes(await RoleAsync(ahmed, Supervisor));

        JsonElement catalog = await (await ahmed.GetAsync(TestApi.Url("/api/v1/identity/permissions"))).ReadAsync<JsonElement>();
        string[] allowedOnABranchRole = [.. catalog.GetProperty("modules").EnumerateArray()
            .SelectMany(m => m.GetProperty("groups").EnumerateArray())
            .SelectMany(g => g.GetProperty("permissions").EnumerateArray())
            .Where(p => p.GetProperty("minimumLevel").GetString() == "branch")
            .Select(p => p.GetProperty("code").GetString()!)];
        Assert.NotEmpty(permissions);
        Assert.Empty(permissions.Except(allowedOnABranchRole));

        JsonElement saved = await SchoolWorld.SendAsync(ahmed, HttpMethod.Put,
            $"/api/v1/identity/roles/{await Factory.RoleIdAsync(Supervisor)}/permissions", new { permissions }, HttpStatusCode.OK);
        Assert.Equal(permissions, Codes(saved));
    }

    [Fact]
    public async Task TheSharedCatalog_IsChangedByAHeadSupervisor_AndNotByASupervisor()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient huda = await SignInNewUserAsync("huda", Riyadh);
        using HttpClient layla = await SignInNewUserAsync("layla");

        // One definition type for each of the three manage permissions, then the review of what was made.
        foreach (string type in new[] { "domains", "support-levels", "specializations" })
        {
            string url = $"/api/v1/catalog/{type}";
            object definition = new { code = "SPLIT", nameAr = "تجربة", nameEn = "Split" };
            Assert.Equal(HttpStatusCode.Forbidden, (await huda.PostAsJsonAsync(TestApi.Url(url), definition)).StatusCode);
            Guid id = (await SchoolWorld.SendAsync(layla, HttpMethod.Post, url, definition, HttpStatusCode.Created)).GetProperty("id").GetGuid();
            Assert.Equal(HttpStatusCode.Forbidden, (await huda.PostAsync(TestApi.Url($"{url}/{id}/review"), null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await layla.PostAsync(TestApi.Url($"{url}/{id}/review"), null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await huda.GetAsync(TestApi.Url($"{url}/{id}"))).StatusCode);
        }

        // audit.view stays with the Supervisor: it opens the history of their own branch, and of no other.
        Assert.Equal(HttpStatusCode.OK, (await huda.GetAsync(TestApi.Url($"/api/v1/organization/branches/{Riyadh}/history"))).StatusCode);
        Assert.False((await huda.GetAsync(TestApi.Url($"/api/v1/organization/branches/{Jeddah}/history"))).IsSuccessStatusCode);
    }

    [Fact]
    public async Task ASupervisor_ActsOnEveryStudentOfTheirBranches_AndOnNoOther()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid huda = await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh, Dammam);
        Guid omar = await CreateUserAsync(ahmed, "omar", Supervisor, Riyadh);
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);
        Guid inRiyadh = await RegisterAsync(ahmed, Riyadh, saudi, "1700000001");
        Guid alsoInRiyadh = await RegisterAsync(ahmed, Riyadh, saudi, "1700000002");
        Guid inDammam = await RegisterAsync(ahmed, Dammam, saudi, "1700000003");
        Guid inJeddah = await RegisterAsync(ahmed, Jeddah, saudi, "1700000004");

        // Several branches for one Supervisor, several Supervisors in one branch, and no student assigned to anyone.
        Assert.True(await CanActAsync(huda, inRiyadh));
        Assert.True(await CanActAsync(huda, alsoInRiyadh));
        Assert.True(await CanActAsync(huda, inDammam));
        Assert.False(await CanActAsync(huda, inJeddah));
        Assert.True(await CanActAsync(omar, inRiyadh));
        Assert.False(await CanActAsync(omar, inDammam));
        Assert.False(await CanActAsync(huda, Guid.CreateVersion7()));

        // Over HTTP the role reaches the same students, and only those.
        using HttpClient hudaClient = await SignInNewUserAsync("huda", Riyadh);
        Assert.Equal(HttpStatusCode.OK, (await hudaClient.GetAsync(TestApi.Url($"{Students}/{inRiyadh}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await hudaClient.GetAsync(TestApi.Url($"{Students}/{inJeddah}"))).StatusCode);

        JsonElement scope = await ScopeAsync(hudaClient);
        Assert.False(scope.GetProperty("isHeadSupervisor").GetBoolean());
        Assert.Equal(["DMM", "RUH"], BranchCodes(scope));
        JsonElement branch = scope.GetProperty("supervisorBranches")[1];
        Assert.Equal(Riyadh, branch.GetProperty("id").GetGuid());
        Assert.False(string.IsNullOrEmpty(branch.GetProperty("nameAr").GetString()));
        Assert.False(string.IsNullOrEmpty(branch.GetProperty("nameEn").GetString()));
        Assert.True(branch.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task AHeadSupervisor_ActsOnTheStudentsOfEveryBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid layla = await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);
        using HttpClient client = await SignInNewUserAsync("layla");

        foreach ((Guid branch, string idNumber) in new[] { (Riyadh, "1700000011"), (Jeddah, "1700000012"), (Dammam, "1700000013") })
        {
            Guid student = await RegisterAsync(ahmed, branch, saudi, idNumber);
            Assert.True(await CanActAsync(layla, student));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(TestApi.Url($"{Students}/{student}"))).StatusCode);
        }

        JsonElement scope = await ScopeAsync(client);
        Assert.True(scope.GetProperty("isHeadSupervisor").GetBoolean());
        Assert.Empty(BranchCodes(scope));
    }

    [Fact]
    public async Task WhenAStudentMovesBranch_TheAnswerMovesAtOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid huda = await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        Guid omar = await CreateUserAsync(ahmed, "omar", Supervisor, Jeddah);
        Guid layla = await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        Guid student = await RegisterAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000021");
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA }, HttpStatusCode.Created);
        Assert.True(await CanActAsync(huda, student));
        Assert.False(await CanActAsync(omar, student));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ }, HttpStatusCode.OK);

        // The outbox was not delivered in between: nothing has to catch up.
        Assert.False(await CanActAsync(huda, student));
        Assert.True(await CanActAsync(omar, student));
        Assert.True(await CanActAsync(layla, student));
    }

    [Theory]
    [InlineData(Supervisor, true)]
    [InlineData(HeadSupervisor, false)]
    public async Task AnAdministrator_GivesAndRemovesTheRole_AndBothChangesAreAudited(string roleKey, bool inBranch)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid student = await RegisterAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000031");
        Assert.False(await CanActAsync(mohamedId, student));

        HttpResponseMessage given = await AppointAsync(ahmed, mohamedId, await Factory.RoleIdAsync(roleKey), inBranch ? Riyadh : null);
        Assert.Equal(HttpStatusCode.Created, given.StatusCode);
        Guid assignment = (await given.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
        if (inBranch)
        {
            // The Branch Manager approves it, and that makes the assignment.
            using HttpClient sara = await SaraAsync();
            await SchoolWorld.SendAsync(
                sara, HttpMethod.Post, $"/api/v1/identity/supervisor-appointments/{assignment}/approve", null, HttpStatusCode.NoContent);
            JsonElement access = await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"/api/v1/identity/users/{mohamedId}/access", null, HttpStatusCode.OK);
            assignment = access.GetProperty("branches").EnumerateArray().SelectMany(b => b.GetProperty("assignments").EnumerateArray())
                .Single(a => a.GetProperty("roleSystemKey").GetString() == roleKey).GetProperty("id").GetGuid();
        }

        Assert.True(await CanActAsync(mohamedId, student));
        JsonElement scope = await ScopeAsync(mohamed);
        Assert.Equal(!inBranch, scope.GetProperty("isHeadSupervisor").GetBoolean());
        Assert.Equal(inBranch ? ["RUH"] : [], BranchCodes(scope));

        HttpResponseMessage removed = await ahmed.DeleteAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}/access/{assignment}"));
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.False(await CanActAsync(mohamedId, student));
        scope = await ScopeAsync(mohamed);
        Assert.False(scope.GetProperty("isHeadSupervisor").GetBoolean());
        Assert.Empty(BranchCodes(scope));

        JsonElement audit = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/audit?entity=UserRoleAssignment&entityId={assignment}"))).ReadAsync<JsonElement>();
        JsonElement[] rows = [.. audit.GetProperty("items").EnumerateArray()];
        Assert.Equal(["Create", "Delete"], rows.Select(r => r.GetProperty("action").GetString()!).Order());
        Assert.Equal(inBranch ? ApiFactory.Sara : ApiFactory.Ahmed, By("Create"));
        Assert.Equal(ApiFactory.Ahmed, By("Delete"));

        string? By(string action) => rows.Single(r => r.GetProperty("action").GetString() == action).GetProperty("userEmail").GetString();
    }

    [Fact]
    public async Task TheSupervisorRole_NeedsABranch()
    {
        using HttpClient ahmed = await AhmedAsync();

        HttpResponseMessage refused = await AssignAsync(
            ahmed, await Factory.UserIdAsync(ApiFactory.Mohamed), await Factory.RoleIdAsync(Supervisor), null);

        Assert.Equal("identity.access.branch_required", await refused.CodeAsync());
    }

    [Fact]
    public async Task ADeactivatedRoleOrUser_ActsOnNobody()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid huda = await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        Guid layla = await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        Guid student = await RegisterAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000041");
        Assert.True(await CanActAsync(huda, student));
        Assert.True(await CanActAsync(layla, student));

        Guid role = await Factory.RoleIdAsync(Supervisor);
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/roles/{role}/deactivate"), null)).StatusCode);
        Assert.True((await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/users/{layla}/deactivate"), null)).IsSuccessStatusCode);

        Assert.False(await CanActAsync(huda, student));
        Assert.False(await CanActAsync(layla, student));
    }

    [Fact]
    [Trait("Category", "Lists")]
    public async Task TheHigherRoles_KeepTheirAccess_AndAreNotSupervisors()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);
        Guid student = await RegisterAsync(ahmed, Riyadh, saudi, "1700000051");
        await CreateUserAsync(ahmed, "coordinator", "academic_coordinator", Riyadh);
        using HttpClient admin = await AdminAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await SignInNewUserAsync("coordinator", Riyadh);

        foreach (HttpClient client in new[] { admin, ahmed, sara, coordinator })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(TestApi.Url($"{Students}/{student}"))).StatusCode);
            JsonElement scope = await ScopeAsync(client);
            Assert.False(scope.GetProperty("isHeadSupervisor").GetBoolean());
            Assert.Empty(BranchCodes(scope));
        }

        Assert.Equal(Sorted(BranchManagerDefaults), Codes(await RoleAsync(ahmed, "branch_manager")));
        Assert.Equal(Sorted(AcademicCoordinatorDefaults), Codes(await RoleAsync(ahmed, "academic_coordinator")));

        // The administrators have no list of their own: they hold every permission there is but the ones withheld from them.
        JsonElement catalog = await (await ahmed.GetAsync(TestApi.Url("/api/v1/identity/permissions"))).ReadAsync<JsonElement>();
        string[] every = Sorted(catalog.GetProperty("modules").EnumerateArray()
            .SelectMany(m => m.GetProperty("groups").EnumerateArray())
            .SelectMany(g => g.GetProperty("permissions").EnumerateArray())
            .Select(p => p.GetProperty("code").GetString()!)
            .Except(NotForAdministrators));
        Assert.Equal(every.Except(OrganizationAdministratorOnly), Codes(await RoleAsync(ahmed, "platform_admin")));
        Assert.Equal(every, Codes(await RoleAsync(ahmed, "company_admin")));
    }

    [Fact]
    public async Task ABranchManager_NeitherAppointsNorRemovesASupervisor_ButStillAppointsATeacherAndASpecialist()
    {
        // Sara holds every permission of the Supervisor role in Riyadh; appointing one is for the Head Supervisor and the administrators.
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid supervisor = await Factory.RoleIdAsync(Supervisor);
        Guid headSupervisor = await Factory.RoleIdAsync(HeadSupervisor);

        Assert.Equal(ExceedsScope, await (await AssignAsync(sara, mohamedId, supervisor, Riyadh)).CodeAsync());
        Assert.Equal(ExceedsScope, await (await AssignAsync(sara, mohamedId, supervisor, Jeddah)).CodeAsync());
        Assert.Equal(ExceedsScope, await (await AssignAsync(sara, mohamedId, headSupervisor, null)).CodeAsync());

        foreach ((Guid role, Guid? branch) in new[] { (supervisor, (Guid?)Riyadh), (headSupervisor, null) })
        {
            HttpResponseMessage given = await AssignAsync(ahmed, mohamedId, role, branch);
            Assert.Equal(HttpStatusCode.Created, given.StatusCode);
            Guid assignment = (await given.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
            HttpResponseMessage removed = await sara.DeleteAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}/access/{assignment}"));
            Assert.Equal(ExceedsScope, await removed.CodeAsync());
        }

        JsonElement scope = await ScopeAsync(await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword));
        Assert.True(scope.GetProperty("isHeadSupervisor").GetBoolean());
        Assert.Equal(["RUH"], BranchCodes(scope));

        Guid other = await CreateUserAsync(ahmed, "omar", "academic_coordinator", Riyadh);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(sara, other, await Factory.RoleIdAsync("teacher"), Riyadh)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(sara, other, await Factory.RoleIdAsync("specialist"), Riyadh)).StatusCode);
    }

    [Fact]
    public async Task AHeadSupervisor_AppointsAndRemovesASupervisor_InAnyBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        Guid student = await RegisterAsync(ahmed, Jeddah, await StudentFileTests.SaudiAsync(ahmed), "1700000061");
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);

        // The reads of the access screen: the role, the user, the user's access.
        JsonElement roles = await SchoolWorld.SendAsync(layla, HttpMethod.Get, "/api/v1/identity/roles?pageSize=100&status=active", null, HttpStatusCode.OK);
        Guid supervisor = roles.GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("systemKey").GetString() == Supervisor).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await layla.GetAsync(TestApi.Url($"/api/v1/identity/roles/{supervisor}"))).StatusCode);
        Assert.Equal([mohamedId], await FoundAsync(layla, ApiFactory.Mohamed));
        await SchoolWorld.SendAsync(layla, HttpMethod.Get, $"/api/v1/identity/users/{mohamedId}/access", null, HttpStatusCode.OK);

        foreach (Guid branch in new[] { Riyadh, Jeddah })
        {
            HttpResponseMessage given = await AssignAsync(layla, mohamedId, supervisor, branch);
            Assert.Equal(HttpStatusCode.Created, given.StatusCode);
            Guid assignment = (await given.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
            Assert.Equal(branch == Jeddah, await CanActAsync(mohamedId, student));

            HttpResponseMessage removed = await layla.DeleteAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}/access/{assignment}"));
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
            Assert.False(await CanActAsync(mohamedId, student));
        }
    }

    [Theory]
    [InlineData(HeadSupervisor, false)]
    [InlineData("company_admin", false)]
    [InlineData("teacher", true)]
    [InlineData("specialist", true)]
    public async Task AHeadSupervisor_NeitherGivesNorRemovesAnyOtherRole(string roleKey, bool inBranch)
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        Guid omar = await CreateUserAsync(ahmed, "omar", "academic_coordinator", Riyadh);
        using HttpClient layla = await SignInNewUserAsync("layla");
        Guid role = await Factory.RoleIdAsync(roleKey);

        Assert.Equal(ExceedsScope, await (await AssignAsync(layla, omar, role, inBranch ? Riyadh : null)).CodeAsync());

        HttpResponseMessage given = await AssignAsync(ahmed, omar, role, inBranch ? Riyadh : null);
        Assert.Equal(HttpStatusCode.Created, given.StatusCode);
        Guid assignment = (await given.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(ExceedsScope, await (await layla.DeleteAsync(TestApi.Url($"/api/v1/identity/users/{omar}/access/{assignment}"))).CodeAsync());
    }

    [Fact]
    public async Task AHeadSupervisor_GivesNoRoleWhosePermissionsTheyHappenToHold()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        Guid viewer = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = "مطلع", nameEn = "Viewer", level = "branch", permissions = CatalogViewOnly }, HttpStatusCode.Created))
            .GetProperty("id").GetGuid();

        HttpResponseMessage refused = await AssignAsync(layla, await Factory.UserIdAsync(ApiFactory.Mohamed), viewer, Riyadh);

        Assert.Equal(ExceedsScope, await refused.CodeAsync());
    }

    [Fact]
    public async Task AHeadSupervisor_FindsTheStaff_AndNeitherParentsNorProfiles_AndAdministersNoAccount()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        await RegisterAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000071");
        Guid parent = await Factory.ScalarAsync<Guid>("""
            select a."UserId" from identity.user_role_assignments a join identity.roles r on r."Id" = a."RoleId" where r."SystemKey" = 'parent' limit 1
            """);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        const string users = "/api/v1/identity/users";

        Guid[] found = await FoundAsync(layla, "");
        Assert.Contains(mohamedId, found);
        Assert.DoesNotContain(parent, found);
        Assert.Contains(parent, await FoundAsync(ahmed, ""));
        Assert.Equal(HttpStatusCode.NotFound, (await layla.GetAsync(TestApi.Url($"{users}/{parent}/access"))).StatusCode);

        foreach (string closed in new[] { $"{users}/{mohamedId}", $"{users}/{mohamedId}/history", $"{users}/{mohamedId}/sessions", "/api/v1/identity/permissions" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await layla.GetAsync(TestApi.Url(closed))).StatusCode);
        }

        foreach (string action in new[] { "", $"/{mohamedId}/reset-password", $"/{mohamedId}/deactivate", $"/{mohamedId}/revoke-access" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await layla.PostAsJsonAsync(TestApi.Url(users + action), new { })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await layla.PutAsJsonAsync(TestApi.Url($"{users}/{mohamedId}"), new { })).StatusCode);
    }

    [Theory]
    [InlineData(HeadSupervisor, "identity.supervisors.appoint")]
    [InlineData("specialist", "iep.specialists.assignable")]
    public async Task AnExistingRole_GainsANewDefaultOnce_AndAnAdministratorMayTakeItAway(string roleKey, string added)
    {
        Guid role = await Factory.RoleIdAsync(roleKey);
        const string dropPermission = "delete from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = @p";

        // A database from the release before: never granted.
        await Factory.ExecuteAsync(dropPermission, ("r", role), ("p", added));
        await Factory.ExecuteAsync(
            "delete from identity.system_role_default_grants where \"RoleId\" = @r and \"PermissionCode\" = @p", ("r", role), ("p", added));
        await Factory.SeedAsync();
        Assert.Contains(added, await PermissionsOfAsync(role));

        await Factory.ExecuteAsync(dropPermission, ("r", role), ("p", added));
        await Factory.SeedAsync();
        Assert.DoesNotContain(added, await PermissionsOfAsync(role));
    }

    [Fact]
    public async Task ABranchManager_DoesNotCreateAUserWhoIsASupervisor()
    {
        using HttpClient sara = await SaraAsync();

        HttpResponseMessage refused = await sara.PostAsJsonAsync(TestApi.Url("/api/v1/identity/users"), new
        {
            fullName = "huda",
            email = "huda@masara.test",
            assignments = new[] { new { roleId = await Factory.RoleIdAsync(Supervisor), branchId = Riyadh } },
            sendInvitation = false,
        });

        Assert.Equal(ExceedsScope, await refused.CodeAsync());
    }
    [Fact]
    public async Task TheScope_NeedsASignedInUser()
    {
        using HttpClient anonymous = Factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url(Scope))).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "Lists")]
    public async Task Upgrading_MakesTheHoldersOfTheOldRole_HeadSupervisors(bool someoneHoldsIt)
    {
        Guid oldRole = await Factory.RoleIdAsync(HeadSupervisor);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        string[] before = await PermissionsOfAsync(oldRole);
        Assert.Equal(Sorted([.. SupervisorDefaults, .. HeadOnly]), before);
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        DbContext identity = IdentityContext(services.ServiceProvider);
        try
        {
            // The database as the release before left it: one role, under its old name. Today's API does not work with it.
            await identity.GetService<IMigrator>().MigrateAsync("20261223230142_RemoveDiagnosisPermissions");
            // Nobody held the role that did not exist yet, so Hessa's goes too.
            Guid added = await Factory.RoleIdAsync(Supervisor);
            Assert.Equal(1, await Factory.ExecuteAsync("delete from identity.user_role_assignments where \"RoleId\" = @r", ("r", added)));
            await Factory.ExecuteAsync("delete from identity.role_permissions where \"RoleId\" = @r", ("r", added));
            await Factory.ExecuteAsync("delete from identity.roles where \"Id\" = @r", ("r", added));
            Assert.Equal("Special Education Supervisor", await NameAsync(oldRole));
            if (someoneHoldsIt)
            {
                await Factory.ExecuteAsync("""
                    insert into identity.user_role_assignments ("Id", "UserId", "RoleId", "ScopeType", "AssignedAt") values (gen_random_uuid(), @u, @r, 'Platform', now())
                    """, ("u", mohamedId), ("r", oldRole));
            }

            // An administrator may already have made a role with the new name.
            await Factory.ExecuteAsync("""
                insert into identity.roles ("Id", "NameAr", "NameEn", "NormalizedName", "Level", "IsSystem", "IsActive", "CreatedAt")
                values (gen_random_uuid(), 'مشرف عام', 'Head special education supervisor', 'HEAD SPECIAL EDUCATION SUPERVISOR', 'Platform', false, true, now())
                """);
        }
        finally
        {
            await identity.Database.MigrateAsync();
        }

        await Factory.SeedAsync();

        Assert.Equal(oldRole, await Factory.RoleIdAsync(HeadSupervisor));
        Assert.Equal("Head Special Education Supervisor", await NameAsync(oldRole));
        Assert.Equal(before, await PermissionsOfAsync(oldRole));
        Guid supervisor = await Factory.RoleIdAsync(Supervisor);
        Assert.Equal("Special Education Supervisor", await NameAsync(supervisor));
        Assert.Equal(Sorted(SupervisorDefaults), await PermissionsOfAsync(supervisor));
        Assert.Equal(1L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.roles where \"NameEn\" = 'Head special education supervisor (custom)'"));
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        JsonElement scope = await ScopeAsync(mohamed);
        Assert.Equal(someoneHoldsIt, scope.GetProperty("isHeadSupervisor").GetBoolean());
        Assert.Empty(BranchCodes(scope));
    }

    private static async Task<Guid[]> FoundAsync(HttpClient client, string search)
    {
        JsonElement page = await SchoolWorld.SendAsync(client, HttpMethod.Get, $"/api/v1/identity/users?pageSize=100&search={search}", null, HttpStatusCode.OK);
        return [.. page.GetProperty("items").EnumerateArray().Select(u => u.GetProperty("id").GetGuid())];
    }

    private static DbContext IdentityContext(IServiceProvider services) =>
        services.GetServices<ModuleDbContextType>()
            .Select(t => (DbContext)services.GetRequiredService(t.ContextType))
            .Single(c => c.Model.GetDefaultSchema() == "identity");

    private Task<string> NameAsync(Guid roleId) =>
        Factory.ScalarAsync<string>("select \"NameEn\" from identity.roles where \"Id\" = @r", ("r", roleId));

    private async Task<string[]> PermissionsOfAsync(Guid roleId) =>
        Sorted(await Factory.ScalarAsync<string[]>(
            "select array_agg(\"PermissionCode\"::text) from identity.role_permissions where \"RoleId\" = @r", ("r", roleId)));

    /// <summary>In the order the API lists a role's permissions.</summary>
    private static string[] Sorted(IEnumerable<string> codes) => [.. codes.Order(StringComparer.Ordinal)];

    private async Task<bool> CanActAsync(Guid userId, Guid studentId)
    {
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        return await services.ServiceProvider.GetRequiredService<ISpecialEducationSupervision>().CanActAsSupervisorAsync(userId, studentId);
    }

    private async Task<JsonElement> RoleAsync(HttpClient client, string key) =>
        await (await client.GetAsync(TestApi.Url($"/api/v1/identity/roles/{await Factory.RoleIdAsync(key)}"))).ReadAsync<JsonElement>();

    private static string[] Codes(JsonElement role) =>
        [.. role.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!)];

    private static async Task<JsonElement> ScopeAsync(HttpClient client) =>
        await SchoolWorld.SendAsync(client, HttpMethod.Get, Scope, null, HttpStatusCode.OK);

    private static string[] BranchCodes(JsonElement scope) =>
        [.. scope.GetProperty("supervisorBranches").EnumerateArray().Select(b => b.GetProperty("code").GetString()!)];

    private static async Task<Guid> RegisterAsync(HttpClient client, Guid branch, Guid nationality, string idNumber) =>
        (await StudentFileTests.RegisterWithGuardianAsync(client, branch, nationality, idNumber)).GetProperty("id").GetGuid();
}
