using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Identity.Contracts.Users;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;
using Students.Contracts;

namespace Integration.Tests.Identity;

/// <summary>The appointment of a Supervisor waits until a Branch Manager of the branch approves it. Ahmed is the Organization
/// Administrator, Layla the Head Supervisor and Sara the Branch Manager of Riyadh. Mohamed, a specialist in Riyadh and Dammam,
/// is to be Supervisor. Jeddah and Dammam have no Branch Manager at first.</summary>
public sealed class SupervisorAppointmentTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Supervisor = "branch_special_education_supervisor";
    private const string HeadSupervisor = "special_education_supervisor";
    private const string BranchManager = "branch_manager";
    private const string Users = "/api/v1/identity/users";
    private const string Appointments = "/api/v1/identity/supervisor-appointments";
    private const string NotFound = "identity.supervisor_appointments.not_found";
    private const string Asked = "identity.supervisor_appointment_asked";
    private const string Approved = "identity.supervisor_appointment_approved";
    private const string Declined = "identity.supervisor_appointment_declined";
    private const string Reason = "لدينا مشرف في الفرع";

    [Theory]
    [InlineData("Organization Administrator")]
    [InlineData("Head Supervisor")]
    public async Task AnAppointment_IsSavedAsWaiting_WithWhoAskedAndWhen_AndGivesNothingUntilThen(string who)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        HttpClient by = who == "Head Supervisor" ? layla : ahmed;
        Guid byId = await Factory.UserIdAsync(by == layla ? "layla@masara.test" : ApiFactory.Ahmed);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid student = await StudentAsync(ahmed, Jeddah);

        HttpResponseMessage response = await AppointAsync(by, mohamedId, await Factory.RoleIdAsync(Supervisor), Jeddah);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement answer = await response.ReadAsync<JsonElement>();
        Assert.True(answer.GetProperty("isWaiting").GetBoolean());
        Assert.Equal($"{Users}/{mohamedId}/supervisor-appointments/{Id(answer)}", response.Headers.Location!.OriginalString);

        JsonElement access = await AccessAsync(by, mohamedId);
        JsonElement waiting = Assert.Single(access.GetProperty("waitingAppointments").EnumerateArray());
        Assert.Equal(Id(answer), Id(waiting));
        Assert.Equal(mohamedId, Id(waiting.GetProperty("user")));
        Assert.Equal("JED", waiting.GetProperty("branch").GetProperty("code").GetString());
        Assert.Equal(byId, Id(waiting.GetProperty("askedBy")));
        Assert.Equal(by == layla ? "layla" : "Ahmed Al-Harbi", waiting.GetProperty("askedBy").GetProperty("fullName").GetString());
        Assert.InRange(waiting.GetProperty("askedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.False(waiting.GetProperty("branchHasManager").GetBoolean());
        Assert.DoesNotContain(access.GetProperty("branches").EnumerateArray(), b => b.GetProperty("branchId").GetGuid() == Jeddah);

        // Nothing of the role: no branch to work in, no students, and in no list of Supervisors, which is whom messages go to.
        Assert.Empty(await SupervisorBranchesAsync(mohamed));
        mohamed.WorkIn(Jeddah);
        Assert.Equal("identity.scope.branch_not_accessible", await (await mohamed.GetAsync(TestApi.Url($"/api/v1/students/{student}"))).CodeAsync());
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        Assert.False(await services.ServiceProvider.GetRequiredService<ISpecialEducationSupervision>().CanActAsSupervisorAsync(mohamedId, student));
        IUserDirectory directory = services.ServiceProvider.GetRequiredService<IUserDirectory>();
        Assert.Empty(await directory.GetSupervisorsOfBranchAsync(Jeddah));
        Assert.Empty(await directory.GetBranchesWithSupervisorAsync([Jeddah]));
    }

    [Fact]
    public async Task AUserCreatedAsSupervisor_Waits_AndSignsInWithoutARole_WhileTheirOtherRolesCountAtOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        (Guid reem, HttpClient hers) = await CreateAsync("reem", (Supervisor, Riyadh));
        (Guid huda, HttpClient alsoTeacher) = await CreateAsync("huda", (Supervisor, Riyadh), ("teacher", Jeddah));

        foreach (Guid user in new[] { reem, huda })
        {
            JsonElement waiting = Assert.Single((await AccessAsync(ahmed, user)).GetProperty("waitingAppointments").EnumerateArray());
            Assert.Equal(await Factory.UserIdAsync(ApiFactory.Ahmed), Id(waiting.GetProperty("askedBy")));
            Assert.True(waiting.GetProperty("branchHasManager").GetBoolean());
        }

        Assert.Empty(await MyBranchesAsync(hers));
        Assert.Empty(await PermissionsAsync(hers));
        Assert.Equal(["JED"], await MyBranchesAsync(alsoTeacher));

        async Task<(Guid Id, HttpClient Client)> CreateAsync(string name, params (string Role, Guid Branch)[] roles)
        {
            List<object> assignments = [];
            foreach ((string role, Guid branchId) in roles)
            {
                assignments.Add(new { roleId = await Factory.RoleIdAsync(role), branchId });
            }

            string email = $"{name}@masara.test";
            JsonElement created = await SchoolWorld.SendAsync(
                ahmed, HttpMethod.Post, Users, new { fullName = name, email, assignments, sendInvitation = false }, HttpStatusCode.Created);
            string temporary = created.GetProperty("temporaryPassword").GetString()!;
            using HttpClient first = await Factory.SignInAsync(email, temporary);
            await SchoolWorld.SendAsync(first, HttpMethod.Post, "/api/v1/identity/auth/change-password",
                new { currentPassword = temporary, newPassword = NewPassword }, HttpStatusCode.NoContent);
            return (Id(created.GetProperty("user")), await Factory.SignInAsync(email, NewPassword));
        }
    }

    [Fact]
    public async Task WhoIsSupervisorThere_OrWaitsToBe_IsNotAppointedThereAgain()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid role = await Factory.RoleIdAsync(Supervisor);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        await AskAsync(ahmed, mohamedId, Riyadh);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "identity.access.already_waiting", AppointAsync(ahmed, mohamedId, role, Riyadh));
        // Hessa was Supervisor of Riyadh before there was anything to approve.
        await AssertRefusedAsync(
            HttpStatusCode.Conflict, "identity.access.already_assigned", AppointAsync(ahmed, await Factory.UserIdAsync(ApiFactory.Hessa), role, Riyadh));

        await AskAsync(ahmed, mohamedId, Jeddah);
    }

    [Fact]
    public async Task OnlyTheSupervisorRole_Waits()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);

        foreach ((string role, Guid? branch) in new[] { (HeadSupervisor, (Guid?)null), ("teacher", Riyadh), (BranchManager, Jeddah) })
        {
            HttpResponseMessage response = await AppointAsync(ahmed, mohamedId, await Factory.RoleIdAsync(role), branch);
            Assert.False((await response.ReadAsync<JsonElement>()).GetProperty("isWaiting").GetBoolean());
        }

        JsonElement access = await AccessAsync(ahmed, mohamedId);
        Assert.Empty(access.GetProperty("waitingAppointments").EnumerateArray());
        Assert.Equal(HeadSupervisor, Assert.Single(access.GetProperty("platform").EnumerateArray()).GetProperty("roleSystemKey").GetString());
    }

    [Fact]
    public async Task WhoeverMayAppoint_Withdraws_AndABranchManagerDoesNot()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient sara = await SaraAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);

        foreach ((HttpClient asks, HttpClient withdraws) in new[] { (ahmed, layla), (layla, ahmed) })
        {
            Guid id = await AskAsync(asks, mohamedId, Riyadh);
            Assert.Equal(HttpStatusCode.Forbidden, (await WithdrawAsync(sara, mohamedId, id)).StatusCode);
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, WithdrawAsync(withdraws, await Factory.UserIdAsync(ApiFactory.Hessa), id));

            Assert.Equal(HttpStatusCode.NoContent, (await WithdrawAsync(withdraws, mohamedId, id)).StatusCode);

            Assert.Empty(await ToDecideAsync(sara));
            Assert.Empty((await AccessAsync(ahmed, mohamedId)).GetProperty("waitingAppointments").EnumerateArray());
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, WithdrawAsync(withdraws, mohamedId, id));
        }
    }

    [Fact]
    public async Task WithoutABranchManager_ItWaits_AndWhoeverBecomesOne_FindsAndApprovesIt()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid id = await AskAsync(ahmed, mohamedId, Dammam);
        await Factory.ProcessOutboxAsync();

        using HttpClient manal = await StaffAsync(ahmed, "manal", BranchManager, Dammam);

        Assert.True(Assert.Single((await AccessAsync(ahmed, mohamedId)).GetProperty("waitingAppointments").EnumerateArray())
            .GetProperty("branchHasManager").GetBoolean());
        Assert.Equal(id, Id(Assert.Single(await ToDecideAsync(manal))));
        Assert.Equal(HttpStatusCode.NoContent, (await ApproveAsync(manal, id)).StatusCode);
    }

    [Fact]
    public async Task AnApproval_GivesTheRightsThere_WithoutSigningInAgain()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient noura = await StaffAsync(ahmed, "noura", "teacher", Jeddah);
        Guid nouraId = await Factory.UserIdAsync("noura@masara.test");
        Guid student = await StudentAsync(ahmed, Riyadh);
        Assert.Empty(await SupervisorBranchesAsync(noura));
        Guid id = await AskAsync(ahmed, nouraId, Riyadh);

        JsonElement asked = Assert.Single(await ToDecideAsync(sara));
        Assert.Equal(id, Id(asked));
        Assert.Equal("noura", asked.GetProperty("user").GetProperty("fullName").GetString());
        Assert.Equal("RUH", asked.GetProperty("branch").GetProperty("code").GetString());
        Assert.Equal("Ahmed Al-Harbi", asked.GetProperty("askedBy").GetProperty("fullName").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await ApproveAsync(sara, id)).StatusCode);

        Assert.Equal(["RUH"], await SupervisorBranchesAsync(noura));
        noura.WorkIn(Riyadh);
        Assert.Equal(HttpStatusCode.OK, (await noura.GetAsync(TestApi.Url($"/api/v1/students/{student}"))).StatusCode);
        Assert.Contains("iep.class_schedules.manage", await PermissionsAsync(noura));
        Assert.Empty((await AccessAsync(ahmed, nouraId)).GetProperty("waitingAppointments").EnumerateArray());
        Assert.Empty(await ToDecideAsync(sara));
    }

    [Fact]
    public async Task ADecline_NeedsAReason_AndRemovesTheAppointment()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid id = await AskAsync(ahmed, mohamedId, Riyadh);

        foreach (string? reason in new[] { null, "  ", new string('a', 1001) })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "validation.failed", DeclineAsync(sara, id, reason));
        }

        Assert.Single(await ToDecideAsync(sara));
        Assert.Equal(HttpStatusCode.NoContent, (await DeclineAsync(sara, id, Reason)).StatusCode);

        Assert.Empty(await ToDecideAsync(sara));
        Assert.Empty(await SupervisorBranchesAsync(mohamed));
        Assert.Empty((await AccessAsync(ahmed, mohamedId)).GetProperty("waitingAppointments").EnumerateArray());
    }

    [Fact]
    public async Task NobodyButABranchManagerOfTheBranch_SeesItInTheList_OrDecidesIt()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient admin = await AdminAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient omar = await StaffAsync(ahmed, "omar", BranchManager, Jeddah);
        using HttpClient nora = await StaffAsync(ahmed, "nora", "academic_coordinator", Riyadh);
        using HttpClient hessa = await Factory.SignInAsync(ApiFactory.Hessa, ApiFactory.DemoPassword, Riyadh);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Guid id = await AskAsync(ahmed, await Factory.UserIdAsync(ApiFactory.Mohamed), Riyadh);

        foreach (HttpClient other in new[] { ahmed, admin, layla, omar, nora, hessa, mohamed })
        {
            Assert.Empty(await ToDecideAsync(other));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, ApproveAsync(other, id));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, DeclineAsync(other, id, Reason));
        }

        using HttpClient sara = await SaraAsync();
        Assert.Single(await ToDecideAsync(sara));
    }

    [Theory]
    [InlineData("approve", "decline")]
    [InlineData("decline", "approve")]
    [InlineData("approve", "withdraw")]
    [InlineData("withdraw", "approve")]
    public async Task OfTwoAtTheSameMoment_OneCounts_AndTheOtherFindsNothing(string first, string second)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient manal = await StaffAsync(ahmed, "manal", BranchManager, Riyadh);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid id = await AskAsync(ahmed, mohamedId, Riyadh);

        // Both wait for the row, so neither has seen what the other does.
        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from identity.supervisor_appointments where \"Id\" = @id for update", [("id", id)], () => SendAsync(first, sara), () => SendAsync(second, manal));

        Assert.Equal(HttpStatusCode.NoContent, answers[0].StatusCode);
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, Task.FromResult(answers[1]));
        Assert.Equal(first == "approve" ? ["RUH"] : [], await SupervisorBranchesAsync(mohamed));

        Task<HttpResponseMessage> SendAsync(string action, HttpClient manager) => action switch
        {
            "approve" => ApproveAsync(manager, id),
            "decline" => DeclineAsync(manager, id, Reason),
            _ => WithdrawAsync(ahmed, mohamedId, id),
        };
    }

    [Theory]
    [InlineData(false, "identity.access.already_waiting")]
    [InlineData(true, "identity.access.already_assigned")]
    public async Task AnAppointment_ThatMeetsAnotherOne_OrItsApproval_IsRefused(bool waitsAlready, string code)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid role = await Factory.RoleIdAsync(Supervisor);
        Guid? id = waitsAlready ? await AskAsync(ahmed, mohamedId, Riyadh) : null;

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from identity.users where \"Id\" = @id for no key update", [("id", mohamedId)],
            () => id is { } waiting ? ApproveAsync(sara, waiting) : AppointAsync(ahmed, mohamedId, role, Riyadh),
            () => AppointAsync(ahmed, mohamedId, role, Riyadh));

        Assert.True(answers[0].IsSuccessStatusCode, await answers[0].Content.ReadAsStringAsync());
        await AssertRefusedAsync(HttpStatusCode.Conflict, code, Task.FromResult(answers[1]));
    }

    [Fact]
    public async Task WhileTheRoleIsDeactivated_NothingIsApproved()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid id = await AskAsync(ahmed, await Factory.UserIdAsync(ApiFactory.Mohamed), Riyadh);
        await SchoolWorld.SendAsync(
            ahmed, HttpMethod.Post, $"/api/v1/identity/roles/{await Factory.RoleIdAsync(Supervisor)}/deactivate", null, HttpStatusCode.NoContent);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "identity.access.role_inactive", ApproveAsync(sara, id));

        Assert.Single(await ToDecideAsync(sara));
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("decline")]
    [InlineData("withdraw")]
    public async Task EveryBranchManager_IsTold_UntilItIsDecidedOrWithdrawn_AndWhoAskedIsToldTheOutcome(string outcome)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient sara = await SaraAsync();
        using HttpClient manal = await StaffAsync(ahmed, "manal", BranchManager, Riyadh);
        using HttpClient omar = await StaffAsync(ahmed, "omar", BranchManager, Jeddah);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid id = await AskAsync(layla, mohamedId, Riyadh);
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient manager in new[] { sara, manal })
        {
            JsonElement told = Assert.Single(await ToldAsync(manager, Asked));
            Assert.Equal("/home", told.GetProperty("link").GetString());
            Assert.Equal(JsonValueKind.Null, told.GetProperty("handledAt").ValueKind);
            string body = told.GetProperty("bodyEn").GetString()!;
            Assert.StartsWith("layla appointed Mohamed Al-Otaibi as Supervisor in ", body, StringComparison.Ordinal);
            Assert.DoesNotContain("{", body + told.GetProperty("bodyAr").GetString(), StringComparison.Ordinal);
        }

        Assert.Empty(await ToldAsync(omar, Asked));
        Assert.Empty(await ToldAsync(layla, Asked));

        HttpResponseMessage done = outcome switch
        {
            "approve" => await ApproveAsync(sara, id),
            "decline" => await DeclineAsync(sara, id, $"  {Reason} "),
            _ => await WithdrawAsync(ahmed, mohamedId, id),
        };
        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient manager in new[] { sara, manal })
        {
            Assert.Equal(JsonValueKind.String, Assert.Single(await ToldAsync(manager, Asked)).GetProperty("handledAt").ValueKind);
        }

        Assert.Equal(outcome == "approve" ? 1 : 0, (await ToldAsync(layla, Approved)).Length);
        JsonElement[] declined = await ToldAsync(layla, Declined);
        Assert.Equal(outcome == "decline" ? 1 : 0, declined.Length);
        foreach (JsonElement told in declined)
        {
            Assert.Equal($"/identity/users/{mohamedId}", told.GetProperty("link").GetString());
            Assert.EndsWith($"Reason: {Reason}", told.GetProperty("bodyEn").GetString(), StringComparison.Ordinal);
        }

        // Nothing leaves the app: 1 is the channel in the app.
        Assert.Equal(0L, await Factory.ScalarAsync<long>("""
            select count(*) from notifications.deliveries d join notifications.notifications n on n."Id" = d."NotificationId"
            where n."TemplateKey" like 'identity.%' and d."Channel" <> 1
            """));
    }

    [Fact]
    public async Task EachStep_IsInTheSecurityEvents_WithWhoAndTheReason()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        await WithdrawAsync(ahmed, mohamedId, await AskAsync(ahmed, mohamedId, Riyadh));
        await DeclineAsync(sara, await AskAsync(ahmed, mohamedId, Riyadh), Reason);
        await ApproveAsync(sara, await AskAsync(ahmed, mohamedId, Riyadh));

        JsonElement page = await SchoolWorld.SendAsync(
            ahmed, HttpMethod.Get, $"/api/v1/identity/security-events?userId={mohamedId}&branchId={Riyadh}&pageSize=100", null, HttpStatusCode.OK);
        JsonElement[] events = [.. page.GetProperty("items").EnumerateArray()];

        Assert.Equal(
            [
                "roleAssigned Sara Al-Qahtani",
                "supervisorAppointmentApproved Sara Al-Qahtani",
                "supervisorAppointmentAsked Ahmed Al-Harbi", "supervisorAppointmentAsked Ahmed Al-Harbi", "supervisorAppointmentAsked Ahmed Al-Harbi",
                "supervisorAppointmentDeclined Sara Al-Qahtani",
                "supervisorAppointmentWithdrawn Ahmed Al-Harbi",
            ],
            events.Select(e => $"{e.GetProperty("type").GetString()} {e.GetProperty("actorName").GetString()}").Order(StringComparer.Ordinal));
        Assert.All(events, e => Assert.Equal(mohamedId, e.GetProperty("targetUserId").GetGuid()));
        Assert.Equal(Reason, events.Single(e => e.GetProperty("type").GetString() == "supervisorAppointmentDeclined")
            .GetProperty("details").GetProperty("reason").GetString());
    }

    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    private async Task<Guid> AskAsync(HttpClient client, Guid userId, Guid branch)
    {
        HttpResponseMessage response = await AppointAsync(client, userId, await Factory.RoleIdAsync(Supervisor), branch);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return Id(await response.ReadAsync<JsonElement>());
    }

    private static Task<HttpResponseMessage> ApproveAsync(HttpClient client, Guid id) => client.PostAsync(TestApi.Url($"{Appointments}/{id}/approve"), null);

    private static Task<HttpResponseMessage> DeclineAsync(HttpClient client, Guid id, string? reason) =>
        client.PostAsJsonAsync(TestApi.Url($"{Appointments}/{id}/decline"), new { reason });

    private static Task<HttpResponseMessage> WithdrawAsync(HttpClient client, Guid userId, Guid id) =>
        client.DeleteAsync(TestApi.Url($"{Users}/{userId}/supervisor-appointments/{id}"));

    private static async Task<JsonElement[]> ToDecideAsync(HttpClient client) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, Appointments, null, HttpStatusCode.OK)).EnumerateArray()];

    private static Task<JsonElement> AccessAsync(HttpClient client, Guid userId) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Users}/{userId}/access", null, HttpStatusCode.OK);

    private static async Task<JsonElement[]> ToldAsync(HttpClient client, string templateKey) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/notifications/me?pageSize=100", null, HttpStatusCode.OK))
            .GetProperty("page").GetProperty("items").EnumerateArray().Where(n => n.GetProperty("templateKey").GetString() == templateKey)];

    private static async Task<string[]> SupervisorBranchesAsync(HttpClient client) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/identity/me/special-education-scope", null, HttpStatusCode.OK))
            .GetProperty("supervisorBranches").EnumerateArray().Select(b => b.GetProperty("code").GetString()!)];

    private static async Task<string[]> MyBranchesAsync(HttpClient client) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/identity/me/branches", null, HttpStatusCode.OK))
            .EnumerateArray().Select(b => b.GetProperty("code").GetString()!)];

    private static async Task<Guid> StudentAsync(HttpClient client, Guid branch) =>
        Id(await StudentFileTests.RegisterWithGuardianAsync(client, branch, await StudentFileTests.SaudiAsync(client), "1700000501"));
}
