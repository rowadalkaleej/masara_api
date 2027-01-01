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
    private const string UserInactive = "identity.supervisor_appointments.user_inactive";
    private const string Made = "identity.supervisor_appointment_made";
    private const string Approved = "identity.supervisor_appointment_approved";
    private const string Declined = "identity.supervisor_appointment_declined";
    private const string Reason = "لدينا مشرف في الفرع";

    [Theory]
    [InlineData("Organization Administrator")]
    [InlineData("Head Supervisor")]
    public async Task AnAppointment_IsSavedAsWaiting_WithWhoAppointedAndWhen_AndGivesNothingUntilThen(string who)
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
        Assert.Equal(byId, Id(waiting.GetProperty("appointedBy")));
        Assert.Equal(by == layla ? "layla" : "Ahmed Al-Harbi", waiting.GetProperty("appointedBy").GetProperty("fullName").GetString());
        Assert.InRange(waiting.GetProperty("appointedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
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
            Assert.Equal(await Factory.UserIdAsync(ApiFactory.Ahmed), Id(waiting.GetProperty("appointedBy")));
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
        await WaitingAsync(ahmed, mohamedId, Riyadh);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "identity.access.already_waiting", AppointAsync(ahmed, mohamedId, role, Riyadh));
        // Hessa was Supervisor of Riyadh before there was anything to approve.
        await AssertRefusedAsync(
            HttpStatusCode.Conflict, "identity.access.already_assigned", AppointAsync(ahmed, await Factory.UserIdAsync(ApiFactory.Hessa), role, Riyadh));

        await WaitingAsync(ahmed, mohamedId, Jeddah);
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

        foreach ((HttpClient appoints, HttpClient withdraws) in new[] { (ahmed, layla), (layla, ahmed) })
        {
            Guid id = await WaitingAsync(appoints, mohamedId, Riyadh);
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
        Guid id = await WaitingAsync(ahmed, mohamedId, Dammam);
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
        Guid id = await WaitingAsync(ahmed, nouraId, Riyadh);

        JsonElement waiting = Assert.Single(await ToDecideAsync(sara));
        Assert.Equal(id, Id(waiting));
        Assert.Equal("noura", waiting.GetProperty("user").GetProperty("fullName").GetString());
        Assert.Equal("RUH", waiting.GetProperty("branch").GetProperty("code").GetString());
        Assert.True(waiting.GetProperty("branchHasManager").GetBoolean());
        Assert.Equal("Ahmed Al-Harbi", waiting.GetProperty("appointedBy").GetProperty("fullName").GetString());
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
        Guid id = await WaitingAsync(ahmed, mohamedId, Riyadh);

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
        using HttpClient tariq = await StaffAsync(ahmed, "tariq", "teacher", Riyadh);
        using HttpClient amal = await StaffAsync(ahmed, "amal", "administrative_staff", Riyadh);
        await GuardianBranchesTests.ChildOfNewGuardianAsync(ahmed, Riyadh);
        using HttpClient guardian = await GuardianBranchesTests.SignInGuardianAsync(Factory);
        Guid id = await WaitingAsync(ahmed, await Factory.UserIdAsync(ApiFactory.Mohamed), Riyadh);

        foreach ((string who, HttpClient other) in new[]
        {
            ("the Organization Administrator", ahmed), ("the Platform Administrator", admin), ("the Head Supervisor", layla),
            ("the Branch Manager of another branch", omar), ("the Academic Coordinator", nora), ("a Supervisor", hessa),
            ("the specialist who is appointed", mohamed), ("a teacher", tariq), ("Administrative Staff", amal), ("a guardian", guardian),
        })
        {
            Assert.Equal((who, 0), (who, (await ToDecideAsync(other)).Length));
            Assert.Equal((who, NotFound), (who, await (await ApproveAsync(other, id)).CodeAsync()));
            Assert.Equal((who, NotFound), (who, await (await DeclineAsync(other, id, Reason)).CodeAsync()));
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
        Guid id = await WaitingAsync(ahmed, mohamedId, Riyadh);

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
        Guid? id = waitsAlready ? await WaitingAsync(ahmed, mohamedId, Riyadh) : null;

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
        Guid id = await WaitingAsync(ahmed, await Factory.UserIdAsync(ApiFactory.Mohamed), Riyadh);
        await SchoolWorld.SendAsync(
            ahmed, HttpMethod.Post, $"/api/v1/identity/roles/{await Factory.RoleIdAsync(Supervisor)}/deactivate", null, HttpStatusCode.NoContent);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "identity.access.role_inactive", ApproveAsync(sara, id));

        Assert.Single(await ToDecideAsync(sara));
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("decline")]
    [InlineData("withdraw")]
    public async Task EveryBranchManager_IsTold_UntilItIsDecidedOrWithdrawn_AndWhoAppointedIsToldTheOutcome(string outcome)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await StaffAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient sara = await SaraAsync();
        using HttpClient manal = await StaffAsync(ahmed, "manal", BranchManager, Riyadh);
        using HttpClient omar = await StaffAsync(ahmed, "omar", BranchManager, Jeddah);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid id = await WaitingAsync(layla, mohamedId, Riyadh);
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient manager in new[] { sara, manal })
        {
            JsonElement told = Assert.Single(await ToldAsync(manager, Made));
            Assert.Equal("/home", told.GetProperty("link").GetString());
            Assert.Equal(JsonValueKind.Null, told.GetProperty("handledAt").ValueKind);
            string body = told.GetProperty("bodyEn").GetString()!;
            Assert.StartsWith("\u2068layla\u2069 appointed \u2068Mohamed Al-Otaibi\u2069 as Supervisor in \u2068", body, StringComparison.Ordinal);
            Assert.DoesNotContain("{", body + told.GetProperty("bodyAr").GetString(), StringComparison.Ordinal);
        }

        Assert.Empty(await ToldAsync(omar, Made));
        Assert.Empty(await ToldAsync(layla, Made));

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
            Assert.Equal(JsonValueKind.String, Assert.Single(await ToldAsync(manager, Made)).GetProperty("handledAt").ValueKind);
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
        await WithdrawAsync(ahmed, mohamedId, await WaitingAsync(ahmed, mohamedId, Riyadh));
        await DeclineAsync(sara, await WaitingAsync(ahmed, mohamedId, Riyadh), Reason);
        await ApproveAsync(sara, await WaitingAsync(ahmed, mohamedId, Riyadh));

        JsonElement page = await SchoolWorld.SendAsync(
            ahmed, HttpMethod.Get, $"/api/v1/identity/security-events?userId={mohamedId}&branchId={Riyadh}&pageSize=100", null, HttpStatusCode.OK);
        JsonElement[] events = [.. page.GetProperty("items").EnumerateArray()];

        Assert.Equal(
            [
                "roleAssigned Sara Al-Qahtani",
                "supervisorAppointmentApproved Sara Al-Qahtani",
                "supervisorAppointmentDeclined Sara Al-Qahtani",
                "supervisorAppointmentMade Ahmed Al-Harbi", "supervisorAppointmentMade Ahmed Al-Harbi", "supervisorAppointmentMade Ahmed Al-Harbi",
                "supervisorAppointmentWithdrawn Ahmed Al-Harbi",
            ],
            events.Select(e => $"{e.GetProperty("type").GetString()} {e.GetProperty("actorName").GetString()}").Order(StringComparer.Ordinal));
        Assert.All(events, e => Assert.Equal(mohamedId, e.GetProperty("targetUserId").GetGuid()));
        Assert.Equal(Reason, events.Single(e => e.GetProperty("type").GetString() == "supervisorAppointmentDeclined")
            .GetProperty("details").GetProperty("reason").GetString());
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("decline")]
    [InlineData("withdraw")]
    public async Task TheAuditLog_HasWhoMadeItAndWhoEndedIt_AndTheReasonOfADecline(string outcome)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid id = await WaitingAsync(ahmed, mohamedId, Riyadh);
        HttpResponseMessage done = outcome switch
        {
            "approve" => await ApproveAsync(sara, id),
            "decline" => await DeclineAsync(sara, id, Reason),
            _ => await WithdrawAsync(ahmed, mohamedId, id),
        };
        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);

        // The reason has a row of its own, with the id of the appointment as its key. So the log shows the two together.
        JsonElement[] rows = [.. (await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"/api/v1/audit?module=identity&entityId={id}", null, HttpStatusCode.OK))
            .GetProperty("items").EnumerateArray()];
        string by = outcome == "withdraw" ? ApiFactory.Ahmed : ApiFactory.Sara;
        string[] expected = [$"Create SupervisorAppointment {ApiFactory.Ahmed}", $"Delete SupervisorAppointment {by}"];
        Assert.Equal(outcome == "decline" ? [.. expected, $"Create SupervisorAppointmentDecline {by}"] : expected,
            rows.Select(r => $"{r.GetProperty("action").GetString()} {r.GetProperty("entityName").GetString()} {r.GetProperty("userEmail").GetString()}")
                .OrderBy(r => r.Contains("Decline", StringComparison.Ordinal)).ThenBy(r => r, StringComparer.Ordinal));
        if (outcome == "decline")
        {
            JsonElement why = rows.Single(r => r.GetProperty("entityName").GetString() == "SupervisorAppointmentDecline").GetProperty("newValues");
            Assert.Equal((Reason, mohamedId, Riyadh), (why.GetProperty("Reason").GetString(), why.GetProperty("UserId").GetGuid(), why.GetProperty("BranchId").GetGuid()));
        }
    }

    [Fact]
    public async Task WhileTheAccountIsDeactivated_NothingIsApproved_AndItIsDeclinedOrWithdrawn()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid id = await WaitingAsync(ahmed, mohamedId, Riyadh);
        Guid other = await WaitingAsync(ahmed, mohamedId, Dammam);
        Assert.True(Assert.Single(await ToDecideAsync(sara)).GetProperty("userIsActive").GetBoolean());
        await DeactivateAsync(ahmed, mohamedId);

        await AssertRefusedAsync(HttpStatusCode.Conflict, UserInactive, ApproveAsync(sara, id));

        Assert.False(Assert.Single(await ToDecideAsync(sara)).GetProperty("userIsActive").GetBoolean());
        Assert.All((await AccessAsync(ahmed, mohamedId)).GetProperty("waitingAppointments").EnumerateArray(), w => Assert.False(w.GetProperty("userIsActive").GetBoolean()));
        Assert.Equal(HttpStatusCode.NoContent, (await DeclineAsync(sara, id, Reason)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await WithdrawAsync(ahmed, mohamedId, other)).StatusCode);
    }

    [Fact]
    public async Task AnApproval_ThatMeetsTheDeactivationOfTheAccount_IsRefused()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid id = await WaitingAsync(ahmed, mohamedId, Riyadh);

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from identity.users where \"Id\" = @id for no key update", [("id", mohamedId)],
            () => ahmed.PostAsync(TestApi.Url($"{Users}/{mohamedId}/deactivate"), null), () => ApproveAsync(sara, id));

        Assert.Equal(HttpStatusCode.NoContent, answers[0].StatusCode);
        await AssertRefusedAsync(HttpStatusCode.Conflict, UserInactive, Task.FromResult(answers[1]));
        Assert.Single(await ToDecideAsync(sara));
    }

    /// <summary>Of the same role, given twice at once, the second finds what the first one saved.</summary>
    [Fact]
    public async Task ARole_ThatMeetsItself_IsGivenOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid role = await Factory.RoleIdAsync("teacher");

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from identity.users where \"Id\" = @id for no key update", [("id", mohamedId)],
            () => AppointAsync(ahmed, mohamedId, role, Jeddah), () => AppointAsync(ahmed, mohamedId, role, Jeddah));

        Assert.Equal(HttpStatusCode.Created, answers[0].StatusCode);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "identity.access.already_assigned", Task.FromResult(answers[1]));
    }

    /// <summary>A Branch Manager counts who could decide it: active, with an active role. A deactivated branch is another reason, and is told apart.</summary>
    [Fact]
    public async Task WhetherTheBranchHasAManager_AgreesWithWhoMayDecide()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        await WaitingAsync(ahmed, mohamedId, Dammam);
        Assert.Equal((false, true), await ManagerAndBranchAsync());

        using HttpClient manal = await StaffAsync(ahmed, "manal", BranchManager, Dammam);
        manal.WorkIn(null);
        Assert.Single(await ToDecideAsync(manal));
        Assert.Equal((true, true), await ManagerAndBranchAsync());

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Dammam}/deactivate", null, HttpStatusCode.OK);
        Assert.Empty(await ToDecideAsync(manal));
        Assert.Equal((true, false), await ManagerAndBranchAsync());

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Dammam}/activate", null, HttpStatusCode.OK);
        await DeactivateAsync(ahmed, await Factory.UserIdAsync("manal@masara.test"));
        Assert.Equal((false, true), await ManagerAndBranchAsync());

        async Task<(bool HasManager, bool IsActive)> ManagerAndBranchAsync()
        {
            JsonElement waiting = Assert.Single((await AccessAsync(ahmed, mohamedId)).GetProperty("waitingAppointments").EnumerateArray());
            return (waiting.GetProperty("branchHasManager").GetBoolean(), waiting.GetProperty("branch").GetProperty("isActive").GetBoolean());
        }
    }

    private static Task DeactivateAsync(HttpClient client, Guid userId) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Users}/{userId}/deactivate", null, HttpStatusCode.NoContent);

    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    private async Task<Guid> WaitingAsync(HttpClient client, Guid userId, Guid branch)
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
