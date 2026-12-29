using System.Net;
using System.Text.Json;
using Integration.Tests.Iep;
using Integration.Tests.Students;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>A guardian who once worked at the school. The work they did for other students names them, so their account outlives their child's data (masara_docs, ADR 1).</summary>
public sealed class FormerStaffTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    [Fact]
    public async Task TheAccountOfFormerStaff_IsKeptWhole_AndTheirWorkForOthersIsStillRead()
    {
        using Recording r = await RecordingAsync();
        await CompleteAsync(r, 0);
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        string schedule = $"/api/v1/iep/branches/{Riyadh}/class-schedule";
        await ReadAsync(SendVersionedAsync(r.Huda, HttpMethod.Post, $"{schedule}/approve?week=2030-01-13", null, null));
        string[] pages =
        [
            IepUrl(Id(r.Iep)), $"{IepUrl(Id(r.Iep))}/history", SessionsUrl(r.Iep), SessionUrl(r.Sessions[0]), ReportsOf(r.Iep), ReportUrl(report), schedule,
            DiagnosisUrl(r.World.Diagnosis),
        ];
        Guid huda = await Factory.UserIdAsync("huda@masara.test");
        Guid child = await ChildOfAsync(r.World.Ahmed, huda, "1700000401");
        await TakeStaffRolesAwayAsync(r.World.Ahmed, huda);
        await LeaveAsync(r.World.Ahmed, child);
        string account = await AccountAsync(huda);

        await Factory.Services.EraseAsync(child, ErasureParts.All);

        Assert.Equal(account, await AccountAsync(huda));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from students.student_guardians where \"UserId\" = @id", ("id", huda)));
        foreach (string page in pages)
        {
            Assert.Equal((page, HttpStatusCode.OK), (page, (await TryGetAsync(r.World.Layla, page)).StatusCode));
        }

        JsonElement read = await GetAsync(r.World.Layla, ReportUrl(report));
        Assert.Contains(huda.ToString(), read.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>The role of a guardian is given and taken away as well, and makes nobody a member of the staff.</summary>
    [Fact]
    public async Task AGuardianWhoLostTheirAccess_WasNeverStaff_AndGoes()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid child = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000402", "سالم")).GetProperty("id").GetGuid();
        Guid father = await Factory.ScalarAsync<Guid>("select \"UserId\" from students.student_guardians where \"StudentId\" = @id", ("id", child));
        await LeaveAsync(ahmed, child);
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments where \"UserId\" = @id", ("id", father)));

        await Factory.Services.EraseAsync(child, ErasureParts.All);

        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from identity.users where \"Id\" = @id", ("id", father)));
    }

    [Fact]
    public async Task AGuardianWhoseAppointmentAsSupervisorWaits_KeepsTheirAccountWhole()
    {
        using HttpClient ahmed = await AhmedAsync();
        (Guid child, Guid father, _) = await AppointedGuardianAsync(ahmed, "1700000403");
        await LeaveAsync(ahmed, child);
        string account = await AccountAsync(father);

        await Factory.Services.EraseAsync(child, ErasureParts.All);

        Assert.Equal(account, await AccountAsync(father));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from identity.supervisor_appointments where \"UserId\" = @id", ("id", father)));
    }

    [Theory]
    [InlineData("decline")]
    [InlineData("withdraw")]
    public async Task AfterADeclineOrAWithdrawal_TheAccountGoes_WithAllThatWasSaidOfTheAppointment(string how)
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        (Guid child, Guid father, Guid appointment) = await AppointedGuardianAsync(ahmed, "1700000404");
        await (how == "decline"
            ? SendAsync(sara, HttpMethod.Post, $"/api/v1/identity/supervisor-appointments/{appointment}/decline", new { reason = "لدينا مشرف" }, HttpStatusCode.NoContent)
            : SendAsync(ahmed, HttpMethod.Delete, $"/api/v1/identity/users/{father}/supervisor-appointments/{appointment}", null, HttpStatusCode.NoContent));
        Assert.Equal(how == "decline" ? 1 : 0, await DeclinesAsync());
        await LeaveAsync(ahmed, child);

        await Factory.Services.EraseAsync(child, ErasureParts.All);

        Assert.Equal("gone", await AccountAsync(father));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from identity.supervisor_appointments"));
        Assert.Equal(0, await DeclinesAsync());
        Assert.Equal(0, await Factory.ScalarAsync<long>(
            "select count(*) from identity.security_events where \"TargetUserId\" = @id and \"Details\" is not null", ("id", father)));
        Assert.Equal(0, await Factory.ScalarAsync<long>("""
            select count(*) from shared.audit_logs
            where entity_name like 'SupervisorAppointment%' and num_nonnulls(entity_id, old_values, new_values, request_path) > 0
            """));

        Task<long> DeclinesAsync() => Factory.ScalarAsync<long>("select count(*) from identity.supervisor_appointment_declines");
    }

    private async Task<(Guid Child, Guid Father, Guid Appointment)> AppointedGuardianAsync(HttpClient ahmed, string idNumber)
    {
        Guid child = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), idNumber, "سالم")).GetProperty("id").GetGuid();
        Guid father = await Factory.ScalarAsync<Guid>("select \"UserId\" from students.student_guardians where \"StudentId\" = @id", ("id", child));
        HttpResponseMessage response = await AppointAsync(ahmed, father, await Factory.RoleIdAsync("branch_special_education_supervisor"), Riyadh);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (child, father, (await response.ReadAsync<JsonElement>()).GetProperty("id").GetGuid());
    }

    private async Task<Guid> ChildOfAsync(HttpClient ahmed, Guid guardian, string idNumber)
    {
        Guid child = (await StudentFileTests.RegisterAsync(
            ahmed, Riyadh, StudentFileTests.Student(await StudentFileTests.SaudiAsync(ahmed), idNumber, "فهد"))).GetProperty("id").GetGuid();
        await FamilyTests.AddGuardianAsync(ahmed, child, new { userId = guardian, link = new { relation = "Mother", hasAccess = true } });
        return child;
    }

    private static Task LeaveAsync(HttpClient ahmed, Guid child) =>
        SendAsync(ahmed, HttpMethod.Put, $"{Students}/{child}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);

    private async Task TakeStaffRolesAwayAsync(HttpClient ahmed, Guid user)
    {
        Guid[] assignments = await Factory.ScalarAsync<Guid[]>("""
            select array_agg(a."Id") from identity.user_role_assignments a join identity.roles r on r."Id" = a."RoleId"
            where a."UserId" = @id and r."SystemKey" is distinct from 'parent'
            """, ("id", user));
        Assert.NotEmpty(assignments);
        foreach (Guid assignment in assignments)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"/api/v1/identity/users/{user}/access/{assignment}"))).StatusCode);
        }
    }

    private Task<string> AccountAsync(Guid user) =>
        Factory.ScalarAsync<string>("select coalesce((select to_jsonb(u)::text from identity.users u where u.\"Id\" = @id), 'gone')", ("id", user));
}
